using System.Text.Json;
using DealDrop.Application.Accounts;
using DealDrop.Application.Deals;
using DealDrop.Application.Reservations;
using DealDrop.Application.Waitlist;
using DealDrop.Domain.Common;
using DealDrop.Domain.Deals;
using DealDrop.Domain.Inventory;
using DealDrop.Domain.Waitlist;
using DealDrop.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace DealDrop.Infrastructure.Waitlist;

internal sealed class PostgresWaitlistStore(DealDropDbContext database, WaitlistAllocation allocation,
    ILogger<PostgresWaitlistStore> logger) : IWaitlistStore, IWaitlistProcessor
{
    private const string JoinOperation = "WaitlistJoin";

    public Task<WaitlistJoinResult> JoinAsync(Guid dealId, ActiveSession actor, string key, string fingerprint,
        CancellationToken cancellationToken) => database.InTransactionAsync(logger, async () =>
    {
        var customerId = actor.User.Id;
        var record = await database.ClaimKeyAsync(customerId, JoinOperation, key, fingerprint, cancellationToken);
        if (record.ResponseBody is not null || record.RequestFingerprint != fingerprint)
        {
            await database.RequireCustomerAsync(actor, cancellationToken);
            if (record.RequestFingerprint != fingerprint)
                throw ReservationException.Conflict("IDEMPOTENCY_CONFLICT", "The key was already used for another request.");

            return JsonSerializer.Deserialize<WaitlistJoinResult>(record.ResponseBody!, JsonSerializerOptions.Web)
                ?? throw new InvalidOperationException("The waitlist join replay record is incomplete.");
        }

        var deal = await database.LockDealAsync(dealId, skipLocked: false, cancellationToken) ?? throw Missing();
        var now = await database.RequireCustomerAsync(actor, cancellationToken);
        var existing = await OwnEntries(customerId).Where(entry => entry.DealId == dealId &&
                (entry.Status == WaitlistStatus.Waiting || entry.Status == WaitlistStatus.Offered))
            .SingleOrDefaultAsync(cancellationToken);
        if (existing is not null)
        {
            return StoreJoinResponse((await Display(database.WaitlistEntries.Where(entry => entry.Id == existing.Id), now)
                .SingleAsync(cancellationToken)).ToDto(staff: false), created: false);
        }

        if (deal.Status == DealStatus.Draft)
            throw Missing();

        var inventory = await database.ReadInventoryAsync(dealId, cancellationToken);
        var effectiveStatus = deal.StatusAt(inventory.AvailableStock, now);
        if (effectiveStatus is not (DealStatus.Live or DealStatus.SoldOut))
            throw ReservationException.Conflict("DEAL_NOT_LIVE", "The deal is not currently open for waitlist registration.");
        if (effectiveStatus != DealStatus.SoldOut)
            throw ReservationException.Conflict("WAITLIST_NOT_SOLD_OUT", "Stock is available for this deal.");

        ReservationService.RequireCustomerCapacity(deal,
            await allocation.CustomerAllocationAsync(dealId, customerId, cancellationToken), 1);
        var entry = WaitlistEntry.Join(Guid.NewGuid(), dealId, customerId, now);
        database.WaitlistEntries.Add(entry);
        await database.SaveChangesAsync(cancellationToken);
        var row = await Display(database.WaitlistEntries.Where(item => item.Id == entry.Id), now).SingleAsync(cancellationToken);
        return StoreJoinResponse(row.ToDto(staff: false), created: true);

        WaitlistJoinResult StoreJoinResponse(WaitlistEntryDto value, bool created)
        {
            var result = new WaitlistJoinResult(value, created);
            record.ResponseStatus = created ? 201 : 200;
            record.ResponseBody = JsonSerializer.Serialize(result, JsonSerializerOptions.Web);
            return result;
        }
    }, cancellationToken);

    public Task<ReservationDto> ClaimAsync(Guid id, ActiveSession actor, CancellationToken cancellationToken) =>
        database.InTransactionAsync(logger, async () =>
        {
            var (entry, deal) = await LockOwnedAsync(id, actor.User.Id, cancellationToken);
            var now = await database.RequireCustomerAsync(actor, cancellationToken);
            if (entry.ReservationId is { } existing)
            {
                var previous = await database.Reservations.AsNoTracking().SingleAsync(item => item.Id == existing,
                    cancellationToken);
                return ReservationDto.From(previous) with { DealTitle = deal.Title };
            }

            if (entry.Status == WaitlistStatus.Expired || (entry.Status == WaitlistStatus.Offered &&
                (!entry.CanClaim(now) || now >= deal.EndAt || deal.Status == DealStatus.Ended)))
            {
                throw ReservationException.Conflict("WAITLIST_OFFER_EXPIRED", "The exclusive offer has expired.");
            }
            if (entry.Status != WaitlistStatus.Offered)
                throw ReservationException.Conflict("WAITLIST_OFFER_UNAVAILABLE", "An outstanding offer is required to claim a hold.");

            var inventory = await database.ReadInventoryAsync(deal.Id, cancellationToken);
            var quantity = await allocation.CustomerAllocationAsync(deal.Id, entry.CustomerId, cancellationToken);
            var reservation = ReservationService.CreateOfferHold(Guid.NewGuid(), deal, inventory, entry.CustomerId, quantity, now);
            database.Reservations.Add(reservation);
            entry.Claim(reservation.Id, now);
            const string reason = "Customer claimed a waitlist offer";
            database.AppendReservationHistory(reservation, null, entry.CustomerId, reason, now);
            allocation.AppendMovement(deal, inventory, entry, StockMovementType.WaitlistClaim, default, entry.CustomerId, reason, now);
            return ReservationDto.From(reservation) with { DealTitle = deal.Title };
        }, cancellationToken);

    public Task<WaitlistEntryDto> LeaveAsync(Guid id, ActiveSession actor, CancellationToken cancellationToken) =>
        database.InTransactionAsync(logger, async () =>
        {
            var (entry, deal) = await LockOwnedAsync(id, actor.User.Id, cancellationToken);
            var now = await database.RequireCustomerAsync(actor, cancellationToken);
            if (entry.Status == WaitlistStatus.Claimed)
                throw ReservationException.Conflict("WAITLIST_OFFER_UNAVAILABLE", "A claimed offer must be managed as a reservation.");

            if (entry.Status is WaitlistStatus.Waiting or WaitlistStatus.Offered)
            {
                var inventory = await database.ReadInventoryAsync(deal.Id, cancellationToken);
                var reason = entry.Status == WaitlistStatus.Offered ? WaitlistReason.OfferDeclined : WaitlistReason.LeftWaitlist;
                allocation.EndParticipation(deal, inventory, entry, now, reason, actor.User.Id);
                await allocation.AfterReleaseAsync(deal, inventory, cancellationToken);
            }

            return new EntryRow(entry, deal.Title, deal.ImageUrl, null).ToDto(staff: false);
        }, cancellationToken);

    public async Task<WaitlistEntryDto> CurrentAsync(Guid dealId, Guid customerId, CancellationToken cancellationToken)
    {
        var now = await database.DatabaseTimeAsync(cancellationToken);
        var latest = OwnEntries(customerId).Where(entry => entry.DealId == dealId)
            .OrderByDescending(entry => entry.QueueSequence).Take(1);
        var row = await Display(latest, now).SingleOrDefaultAsync(cancellationToken) ?? throw Missing();
        return row.ToDto(staff: false);
    }

    public async Task<ReservationPage<WaitlistEntryDto>> ListAsync(Guid customerId, ReservationPaging paging, bool activeOnly,
        CancellationToken cancellationToken)
    {
        var now = await database.DatabaseTimeAsync(cancellationToken);
        var entries = OwnEntries(customerId);
        if (activeOnly)
            entries = ActiveEntries(entries, now);

        var total = await entries.CountAsync(cancellationToken);
        var ordered = activeOnly
            ? entries.OrderByDescending(entry => entry.Status == WaitlistStatus.Offered).ThenBy(entry => entry.OfferExpiresAt)
                .ThenByDescending(entry => entry.QueueSequence)
            : entries.OrderByDescending(entry => entry.QueueSequence);
        var page = ordered.Skip(paging.Offset).Take(paging.PageSize);
        var rows = await Display(page, now).ToListAsync(cancellationToken);
        return new(rows.Select(row => row.ToDto(staff: false)).ToArray(), paging.Page, paging.PageSize, total);
    }

    public async Task<ActiveWaitlistOffers> ActiveOffersAsync(Guid customerId, CancellationToken cancellationToken)
    {
        var now = await database.DatabaseTimeAsync(cancellationToken);
        return new(await ActiveEntries(OwnEntries(customerId), now).CountAsync(entry => entry.Status == WaitlistStatus.Offered,
            cancellationToken));
    }

    public async Task<ReservationPage<WaitlistEntryDto>> StaffListAsync(Guid dealId, DealActor actor, ReservationPaging paging,
        CancellationToken cancellationToken)
    {
        var ownerId = await database.Deals.Where(deal => deal.Id == dealId).Select(deal => (Guid?)deal.CreatedByUserId)
            .SingleOrDefaultAsync(cancellationToken);
        if (ownerId is null || !DealActor.CanManage(actor.UserId, actor.Role, ownerId.Value))
            throw Missing();

        var now = await database.DatabaseTimeAsync(cancellationToken);
        var entries = database.WaitlistEntries.Where(entry => entry.DealId == dealId);
        var total = await entries.CountAsync(cancellationToken);
        var page = entries.OrderBy(entry => entry.CreatedAt).ThenBy(entry => entry.QueueSequence)
            .Skip(paging.Offset).Take(paging.PageSize);
        var rows = await Display(page, now).ToListAsync(cancellationToken);
        return new(rows.Select(row => row.ToDto(staff: true)).ToArray(), paging.Page, paging.PageSize, total);
    }

    public async Task<int> ProcessDueAsync(int batchSize, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(batchSize, 1000);
        var now = await database.DatabaseTimeAsync(cancellationToken);
        var deals = await (
            from entry in database.WaitlistEntries
            join deal in database.Deals on entry.DealId equals deal.Id
            join inventory in database.DealInventories on deal.Id equals inventory.DealId
            where (entry.Status == WaitlistStatus.Waiting || entry.Status == WaitlistStatus.Offered) &&
                (deal.EndAt <= now || deal.Status == DealStatus.Ended || !allocation.EligibleCustomers.Contains(entry.CustomerId) ||
                 (entry.Status == WaitlistStatus.Offered && entry.OfferExpiresAt <= now) ||
                 allocation.CountedReservations.Where(item => item.DealId == deal.Id && item.CustomerId == entry.CustomerId)
                     .Sum(item => (long)item.Quantity) >= deal.CustomerLimit ||
                 (entry.Status == WaitlistStatus.Waiting && deal.GoLiveAt <= now && inventory.AvailableStock > 0))
            group entry by entry.DealId into work
            orderby work.Min(entry => entry.QueueSequence)
            select work.Key).Take(batchSize).ToListAsync(cancellationToken);

        var changed = 0;
        foreach (var id in deals)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (changed >= batchSize)
                break;

            try
            {
                changed += await database.InTransactionAsync(logger, async () =>
                {
                    var deal = await database.LockDealAsync(id, skipLocked: true, cancellationToken);
                    if (deal is null)
                        return 0;

                    var inventory = await database.ReadInventoryAsync(id, cancellationToken);
                    return await allocation.ProcessLockedAsync(deal, inventory, batchSize - changed, cancellationToken);
                }, cancellationToken);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested &&
                (exception is DomainRuleException || exception.GetBaseException() is PostgresException { IsTransient: false }))
            {
                var error = exception.GetBaseException();
                logger.LogError("Waitlist processing failed for deal {DealId} ({ErrorType}, SQLSTATE {SqlState})",
                    id, error.GetType().Name, (error as PostgresException)?.SqlState);
            }
        }

        return changed;
    }

    private async Task<(WaitlistEntry Entry, Deal Deal)> LockOwnedAsync(Guid id, Guid customerId, CancellationToken cancellationToken)
    {
        var query = OwnEntries(customerId).Where(entry => entry.Id == id);
        var dealId = await query.Select(entry => (Guid?)entry.DealId).SingleOrDefaultAsync(cancellationToken) ?? throw Missing();
        var deal = await database.LockDealAsync(dealId, skipLocked: false, cancellationToken) ?? throw Missing();
        return (await query.SingleOrDefaultAsync(cancellationToken) ?? throw Missing(), deal);
    }

    private IQueryable<WaitlistEntry> OwnEntries(Guid customerId) =>
        database.WaitlistEntries.Where(entry => entry.CustomerId == customerId);

    private IQueryable<WaitlistEntry> ActiveEntries(IQueryable<WaitlistEntry> entries, DateTimeOffset now) =>
        from entry in entries
        join deal in database.Deals on entry.DealId equals deal.Id
        where deal.EndAt > now && deal.Status != DealStatus.Ended && (entry.Status == WaitlistStatus.Waiting ||
              (entry.Status == WaitlistStatus.Offered && entry.OfferExpiresAt > now))
        select entry;

    private IQueryable<EntryRow> Display(IQueryable<WaitlistEntry> entries, DateTimeOffset now) =>
        from entry in entries.AsNoTracking()
        join deal in database.Deals on entry.DealId equals deal.Id
        select new EntryRow(entry, deal.Title, deal.ImageUrl,
            entry.Status == WaitlistStatus.Waiting && deal.EndAt > now && deal.Status != DealStatus.Ended
                ? 1 + database.WaitlistEntries.Count(other => other.DealId == entry.DealId &&
                    other.Status == WaitlistStatus.Waiting && allocation.EligibleCustomers.Contains(other.CustomerId) &&
                    (other.CreatedAt < entry.CreatedAt || (other.CreatedAt == entry.CreatedAt && other.QueueSequence < entry.QueueSequence)))
                : null);

    private static ReservationException Missing() => new(404, "RESOURCE_NOT_FOUND", "The waitlist entry or deal does not exist.");

    private sealed record EntryRow(WaitlistEntry Entry, string Title, string ImageUrl, int? Position)
    {
        internal WaitlistEntryDto ToDto(bool staff) => new(Entry.Id, Entry.DealId, Title, ImageUrl, Entry.Status.ToString(),
            Entry.CreatedAt, Entry.OfferedAt, Entry.OfferExpiresAt, Entry.ClaimedAt, Entry.ReservationId, Entry.UpdatedAt,
            Position, Entry.Reason?.ToString()) { CustomerId = staff ? Entry.CustomerId : null };
    }
}
