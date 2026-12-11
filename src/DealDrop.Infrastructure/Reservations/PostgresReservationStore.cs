using System.Text.Json;
using DealDrop.Application.Accounts;
using DealDrop.Application.Reservations;
using DealDrop.Domain.Deals;
using DealDrop.Domain.Inventory;
using DealDrop.Domain.Reservations;
using DealDrop.Infrastructure.Persistence;
using DealDrop.Infrastructure.Waitlist;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace DealDrop.Infrastructure.Reservations;

internal sealed class PostgresReservationStore(DealDropDbContext database, ILogger<PostgresReservationStore> logger,
    WaitlistAllocation waitlist)
    : IReservationStore, IReservationExpiration
{
    private const string ReserveOperation = "Reserve";

    public Task<HoldReceipt> ReserveAsync(Guid dealId, int quantity, ActiveSession actor, string key, string fingerprint,
        CancellationToken cancellationToken) =>
        database.InTransactionAsync(logger, async () =>
        {
            var userId = actor.User.Id;
            var record = await database.ClaimKeyAsync(userId, ReserveOperation, key, fingerprint, cancellationToken);
            if (!string.Equals(record.RequestFingerprint, fingerprint, StringComparison.Ordinal))
            {
                await database.RequireCustomerAsync(actor, cancellationToken);
                throw ReservationException.Conflict("IDEMPOTENCY_CONFLICT", "The key was already used for another request.");
            }

            if (record.ResponseBody is { } stored)
            {
                await database.RequireCustomerAsync(actor, cancellationToken);
                if (record.ResponseStatus != 201 || record.ReservationId is null)
                {
                    throw new InvalidOperationException("The reserve replay record is incomplete.");
                }
                return JsonSerializer.Deserialize<HoldReceipt>(stored, JsonSerializerOptions.Web)
                    ?? throw new InvalidOperationException("The reserve replay body is missing.");
            }

            var deal = await database.LockDealAsync(dealId, skipLocked: false, cancellationToken)
                ?? throw ReservationException.Missing();
            var observedAt = await database.RequireCustomerAsync(actor, cancellationToken);
            var inventory = await database.ReadInventoryAsync(dealId, cancellationToken);
            if (deal.StatusAt(inventory.AvailableStock, observedAt) is DealStatus.Live or DealStatus.SoldOut)
                await waitlist.AssignBeforeReserveAsync(deal, inventory, cancellationToken);
            var allocated = await waitlist.CustomerAllocationAsync(dealId, userId, cancellationToken);
            var now = await database.RequireCustomerAsync(actor, cancellationToken);

            var reservation = ReservationService.CreateHold(Guid.NewGuid(), deal, inventory, userId, quantity, allocated, now);
            database.Reservations.Add(reservation);
            database.AppendReservationMovement(deal, inventory, reservation, null, StockMovementType.Reserve,
                inventory.Reserve(quantity, now), userId, "Customer placed a hold", now);

            var receipt = new HoldReceipt(reservation.Id, quantity, reservation.Status.ToString(),
                reservation.ExpiresAt, reservation.UnitPrice, reservation.Currency);
            record.ReservationId = reservation.Id;
            record.ResponseStatus = 201;
            record.ResponseBody = JsonSerializer.Serialize(receipt, JsonSerializerOptions.Web);
            return receipt;
        }, cancellationToken);

    public Task<ReservationDto> CancelAsync(Guid id, ActiveSession actor, CancellationToken cancellationToken) =>
        database.InTransactionAsync(logger, async () =>
        {
            var customerId = actor.User.Id;
            var dealId = await database.Reservations.Where(item => item.Id == id && item.CustomerId == customerId)
                .Select(item => (Guid?)item.DealId).SingleOrDefaultAsync(cancellationToken)
                ?? throw ReservationException.Missing();
            var deal = await database.LockDealAsync(dealId, skipLocked: false, cancellationToken)
                ?? throw ReservationException.Missing();
            var reservation = await database.LockReservationAsync(dealId, id, skipLocked: false, cancellationToken);
            if (reservation is null || reservation.CustomerId != customerId)
            {
                throw ReservationException.Missing();
            }

            var now = await database.RequireCustomerAsync(actor, cancellationToken);
            ReservationService.CancelHold(reservation, now);
            var inventory = await database.ReadInventoryAsync(dealId, cancellationToken);
            database.AppendReservationMovement(deal, inventory, reservation, ReservationStatus.Held, StockMovementType.Cancel,
                inventory.Release(reservation.Quantity, now), customerId, "Customer cancelled the hold", now);
            await waitlist.AfterReleaseAsync(deal, inventory, cancellationToken);
            return ReservationDto.From(reservation) with { DealTitle = deal.Title };
        }, cancellationToken);

    public async Task<int> ExpireDueAsync(int batchSize, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(batchSize, 1000);
        var cutoff = await database.DatabaseTimeAsync(cancellationToken);
        var due = await database.Reservations.AsNoTracking()
            .Where(item => item.Status == ReservationStatus.Held && item.ExpiresAt <= cutoff)
            .OrderBy(item => item.ExpiresAt).ThenBy(item => item.Id)
            .Select(item => new { item.DealId, item.Id }).Take(batchSize).ToListAsync(cancellationToken);

        var expired = 0;
        foreach (var item in due)
        {
            var changed = await database.InTransactionAsync(logger, async () =>
            {
                var deal = await database.LockDealAsync(item.DealId, skipLocked: true, cancellationToken);
                if (deal is null)
                {
                    return false;
                }

                var reservation = await database.LockReservationAsync(item.DealId, item.Id, skipLocked: true, cancellationToken);
                if (reservation?.Status != ReservationStatus.Held)
                {
                    return false;
                }

                var now = await database.DatabaseTimeAsync(cancellationToken);
                if (now < reservation.ExpiresAt)
                {
                    return false;
                }

                var inventory = await database.ReadInventoryAsync(deal.Id, cancellationToken);
                reservation.Expire(now);
                database.AppendReservationMovement(deal, inventory, reservation, ReservationStatus.Held, StockMovementType.Expire,
                    inventory.Release(reservation.Quantity, now), null, "Reservation hold expired", now);
                await waitlist.AfterReleaseAsync(deal, inventory, cancellationToken);
                return true;
            }, cancellationToken);

            if (changed)
            {
                expired++;
                logger.LogDebug("Expired reservation {ReservationId} for deal {DealId}", item.Id, item.DealId);
            }
        }

        return expired;
    }

    public async Task<ReservationDto> GetAsync(Guid id, AccountDto actor, CancellationToken cancellationToken)
    {
        var row = await DisplayReservations(actor).SingleOrDefaultAsync(item => item.Reservation.Id == id, cancellationToken)
            ?? throw ReservationException.Missing();
        return row.ToDto();
    }

    public async Task<ReservationPage<ReservationDto>> ListAsync(AccountDto actor, ReservationPaging paging,
        CancellationToken cancellationToken)
    {
        var query = DisplayReservations(actor);
        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderByDescending(item => item.Reservation.CreatedAt).ThenBy(item => item.Reservation.Id)
            .Skip(paging.Offset).Take(paging.PageSize).ToListAsync(cancellationToken);
        return new(rows.Select(row => row.ToDto()).ToArray(), paging.Page, paging.PageSize, total);
    }

    public async Task<ReservationPage<ReservationHistoryDto>> HistoryAsync(Guid id, AccountDto actor,
        ReservationPaging paging, CancellationToken cancellationToken)
    {
        if (!await VisibleTo(actor).AnyAsync(item => item.Id == id, cancellationToken))
        {
            throw ReservationException.Missing();
        }

        var query = database.ReservationStatusHistories.AsNoTracking().Where(item => item.ReservationId == id);
        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderBy(item => item.CreatedAt).ThenBy(item => item.Id)
            .Skip(paging.Offset).Take(paging.PageSize).ToListAsync(cancellationToken);
        return new(rows.Select(item => new ReservationHistoryDto(item.Id, item.PreviousStatus?.ToString(),
            item.NewStatus.ToString(), item.ActorUserId, item.ActorType.ToString(), item.Reason, item.CreatedAt)).ToArray(),
            paging.Page, paging.PageSize, total);
    }

    private IQueryable<Reservation> VisibleTo(AccountDto actor)
    {
        var query = database.Reservations.AsNoTracking();
        return actor.Role switch
        {
            BusinessRoles.Admin => query,
            BusinessRoles.Customer => query.Where(item => item.CustomerId == actor.Id),
            BusinessRoles.DealManager => query.Where(item => database.Deals.Any(deal =>
                deal.Id == item.DealId && deal.CreatedByUserId == actor.Id)),
            _ => throw ReservationException.Forbidden()
        };
    }

    private IQueryable<ReservationDisplay> DisplayReservations(AccountDto actor) =>
        from reservation in VisibleTo(actor)
        join deal in database.Deals on reservation.DealId equals deal.Id
        select new ReservationDisplay
        {
            Reservation = reservation,
            DealTitle = deal.Title,
            CustomerName = actor.Role == BusinessRoles.Customer ? null :
                database.Users.Where(user => user.Id == reservation.CustomerId).Select(user => user.FullName).FirstOrDefault()
        };

    private sealed class ReservationDisplay
    {
        internal required Reservation Reservation { get; init; }
        internal required string DealTitle { get; init; }
        internal string? CustomerName { get; init; }

        internal ReservationDto ToDto() => ReservationDto.From(Reservation) with
        {
            DealTitle = DealTitle,
            CustomerName = CustomerName
        };
    }
}
