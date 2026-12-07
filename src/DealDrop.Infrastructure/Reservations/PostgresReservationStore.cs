using System.Text.Json;
using DealDrop.Application.Accounts;
using DealDrop.Application.Reservations;
using DealDrop.Domain.Common;
using DealDrop.Domain.Deals;
using DealDrop.Domain.Inventory;
using DealDrop.Domain.Reservations;
using DealDrop.Infrastructure.Persistence;
using DealDrop.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace DealDrop.Infrastructure.Reservations;

internal sealed class PostgresReservationStore(DealDropDbContext database, ILogger<PostgresReservationStore> logger)
    : IReservationStore, IReservationExpiration
{
    private const string ReserveOperation = "Reserve";

    public Task<HoldReceipt> ReserveAsync(Guid dealId, int quantity, ActiveSession actor, string key, string fingerprint,
        CancellationToken cancellationToken) =>
        database.InTransactionAsync(logger, async () =>
        {
            var userId = actor.User.Id;
            var record = await ClaimKeyAsync(userId, key, fingerprint, cancellationToken);
            if (!string.Equals(record.RequestFingerprint, fingerprint, StringComparison.Ordinal))
            {
                await RequireCustomerAsync(actor, cancellationToken);
                throw ReservationException.Conflict("IDEMPOTENCY_CONFLICT", "The key was already used for another request.");
            }

            if (record.ResponseBody is { } stored)
            {
                await RequireCustomerAsync(actor, cancellationToken);
                if (record.ResponseStatus != 201 || record.ReservationId is null)
                {
                    throw new InvalidOperationException("The reserve replay record is incomplete.");
                }
                return JsonSerializer.Deserialize<HoldReceipt>(stored, JsonSerializerOptions.Web)
                    ?? throw new InvalidOperationException("The reserve replay body is missing.");
            }

            var deal = await database.LockDealAsync(dealId, skipLocked: false, cancellationToken)
                ?? throw ReservationException.Missing();
            var now = await RequireCustomerAsync(actor, cancellationToken);
            var inventory = await database.ReadInventoryAsync(dealId, cancellationToken);
            var allocated = await database.Reservations.Where(item => item.DealId == dealId &&
                item.CustomerId == userId && (item.Status == ReservationStatus.Held ||
                item.Status == ReservationStatus.PaymentPending || item.Status == ReservationStatus.Confirmed))
                .SumAsync(item => (long)item.Quantity, cancellationToken);

            var reservation = ReservationService.CreateHold(Guid.NewGuid(), deal, inventory, userId, quantity, allocated, now);
            database.Reservations.Add(reservation);
            AppendMovement(deal, inventory, reservation, null, StockMovementType.Reserve,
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
            var reservation = await LockReservationAsync(dealId, id, skipLocked: false, cancellationToken);
            if (reservation is null || reservation.CustomerId != customerId)
            {
                throw ReservationException.Missing();
            }

            var now = await RequireCustomerAsync(actor, cancellationToken);
            ReservationService.CancelHold(reservation, now);
            var inventory = await database.ReadInventoryAsync(dealId, cancellationToken);
            AppendMovement(deal, inventory, reservation, ReservationStatus.Held, StockMovementType.Cancel,
                inventory.Release(reservation.Quantity, now), customerId, "Customer cancelled the hold", now);
            return ReservationDto.From(reservation);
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

                var reservation = await LockReservationAsync(item.DealId, item.Id, skipLocked: true, cancellationToken);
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
                AppendMovement(deal, inventory, reservation, ReservationStatus.Held, StockMovementType.Expire,
                    inventory.Release(reservation.Quantity, now), null, "Reservation hold expired", now);
                return true;
            }, cancellationToken);

            if (changed)
            {
                expired++;
                logger.LogInformation("Expired reservation {ReservationId} for deal {DealId}", item.Id, item.DealId);
            }
        }

        return expired;
    }

    public async Task<ReservationDto> GetAsync(Guid id, AccountDto actor, CancellationToken cancellationToken)
    {
        var reservation = await VisibleTo(actor).SingleOrDefaultAsync(item => item.Id == id, cancellationToken)
            ?? throw ReservationException.Missing();
        return ReservationDto.From(reservation);
    }

    public async Task<ReservationPage<ReservationDto>> ListAsync(AccountDto actor, ReservationPaging paging,
        CancellationToken cancellationToken)
    {
        var query = VisibleTo(actor);
        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderByDescending(item => item.CreatedAt).ThenBy(item => item.Id)
            .Skip(paging.Offset).Take(paging.PageSize).ToListAsync(cancellationToken);
        return new(rows.Select(ReservationDto.From).ToArray(), paging.Page, paging.PageSize, total);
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

    private async Task<IdempotencyRecord> ClaimKeyAsync(Guid userId, string key, string fingerprint,
        CancellationToken cancellationToken)
    {
        // The unique key serializes first submissions. READ COMMITTED lets the next statement see the winner's result.
        await database.Database.ExecuteSqlAsync($"""
            INSERT INTO public.idempotency_records
                (id, user_id, operation, idempotency_key, request_fingerprint, created_at)
            VALUES ({Guid.NewGuid()}, {userId}, {ReserveOperation}, {key}, {fingerprint}, clock_timestamp())
            ON CONFLICT (user_id, operation, idempotency_key) DO NOTHING
            """, cancellationToken);

        return await database.IdempotencyRecords.FromSql($"""
            SELECT * FROM public.idempotency_records
            WHERE user_id = {userId} AND operation = {ReserveOperation} AND idempotency_key = {key}
            FOR UPDATE
            """).SingleAsync(cancellationToken);
    }

    private Task<Reservation?> LockReservationAsync(Guid dealId, Guid id, bool skipLocked,
        CancellationToken cancellationToken) =>
        (skipLocked
            ? database.Reservations.FromSql($"SELECT * FROM public.reservations WHERE id = {id} AND deal_id = {dealId} FOR UPDATE SKIP LOCKED")
            : database.Reservations.FromSql($"SELECT * FROM public.reservations WHERE id = {id} AND deal_id = {dealId} FOR UPDATE"))
        .SingleOrDefaultAsync(cancellationToken);

    private async Task<DateTimeOffset> RequireCustomerAsync(ActiveSession actor, CancellationToken cancellationToken)
    {
        await database.LockSessionAsync(actor.User.Id, actor.SessionId, cancellationToken);
        var now = await database.DatabaseTimeAsync(cancellationToken);
        var (valid, role) = await database.ReadLockedSessionAsync(actor.User.Id, actor.SessionId, now, cancellationToken);
        if (!valid)
        {
            throw ReservationException.Unauthorized();
        }
        if (role != BusinessRoles.Customer)
        {
            throw ReservationException.Forbidden();
        }
        return now;
    }

    private void AppendMovement(Deal deal, DealInventory inventory, Reservation reservation, ReservationStatus? previous,
        StockMovementType movement, InventoryDelta delta, Guid? actor, string reason, DateTimeOffset now)
    {
        var actorType = actor is null ? ActorType.System : ActorType.User;
        database.StockLedgerEntries.Add(StockLedgerEntry.Create(Guid.NewGuid(), deal.Id, reservation.Id,
            actor, actorType, movement, delta, reason, now));
        database.ReservationStatusHistories.Add(ReservationStatusHistory.Create(Guid.NewGuid(), reservation.Id,
            previous, reservation.Status, actor, actorType, reason, now));
        deal.RefreshStatus(inventory.AvailableStock, now);
    }
}
