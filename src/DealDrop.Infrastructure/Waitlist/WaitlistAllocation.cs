using DealDrop.Application.Accounts;
using DealDrop.Application.Reservations;
using DealDrop.Application.Waitlist;
using DealDrop.Domain.Common;
using DealDrop.Domain.Deals;
using DealDrop.Domain.Inventory;
using DealDrop.Domain.Reservations;
using DealDrop.Domain.Waitlist;
using DealDrop.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DealDrop.Infrastructure.Waitlist;

internal sealed class WaitlistAllocation(DealDropDbContext database, IOptions<WaitlistOptions> options)
{
    internal IQueryable<Guid> EligibleCustomers =>
        from user in database.Users
        join membership in database.UserRoles on user.Id equals membership.UserId
        join role in database.Roles on membership.RoleId equals role.Id
        where user.IsActive && role.Name == BusinessRoles.Customer
        select user.Id;

    internal IQueryable<Reservation> CountedReservations => database.Reservations.Where(item =>
        item.Status == ReservationStatus.Held || item.Status == ReservationStatus.PaymentPending ||
        item.Status == ReservationStatus.Confirmed);

    internal async Task<long> CustomerAllocationAsync(Guid dealId, Guid customerId, CancellationToken cancellationToken)
    {
        var quantity = await CountedReservations.Where(item => item.DealId == dealId && item.CustomerId == customerId)
            .SumAsync(item => (long)item.Quantity, cancellationToken);
        return quantity + await database.WaitlistEntries.LongCountAsync(item => item.DealId == dealId &&
            item.CustomerId == customerId && item.Status == WaitlistStatus.Offered, cancellationToken);
    }

    internal async Task AfterReleaseAsync(Deal deal, DealInventory inventory, CancellationToken cancellationToken)
    {
        // Customer limit queries must see the releasing reservation or offer's new state.
        await database.SaveChangesAsync(cancellationToken);
        await ProcessLockedAsync(deal, inventory, options.Value.BatchSize, cancellationToken);
    }

    internal async Task AssignBeforeReserveAsync(Deal deal, DealInventory inventory, CancellationToken cancellationToken)
    {
        await ProcessLockedAsync(deal, inventory, options.Value.BatchSize, cancellationToken);
        await database.SaveChangesAsync(cancellationToken);
        if (inventory.AvailableStock > 0 && await database.WaitlistEntries.AnyAsync(entry =>
            entry.DealId == deal.Id && entry.Status == WaitlistStatus.Waiting, cancellationToken))
        {
            throw ReservationException.Conflict("INSUFFICIENT_STOCK",
                "Available units are being assigned to the waitlist.");
        }
    }

    // All callers hold the deal lock. Waiting and offered rows are disjoint under that lock.
    internal async Task<int> ProcessLockedAsync(Deal deal, DealInventory inventory, int budget, CancellationToken cancellationToken)
    {
        var cutoff = await database.DatabaseTimeAsync(cancellationToken);
        var ended = deal.Status == DealStatus.Ended || cutoff >= deal.EndAt;
        var active = database.WaitlistEntries.Where(entry => entry.DealId == deal.Id &&
            (entry.Status == WaitlistStatus.Waiting || entry.Status == WaitlistStatus.Offered));
        var cleanup = await active.Select(entry => new
            {
                Entry = entry,
                Eligible = EligibleCustomers.Contains(entry.CustomerId),
                Allocated = CountedReservations.Where(item => item.DealId == deal.Id && item.CustomerId == entry.CustomerId)
                    .Sum(item => (long)item.Quantity)
            }).Where(row => ended || !row.Eligible || row.Allocated >= deal.CustomerLimit ||
                (row.Entry.Status == WaitlistStatus.Offered && row.Entry.OfferExpiresAt <= cutoff))
            .OrderBy(row => row.Entry.CreatedAt).ThenBy(row => row.Entry.QueueSequence).Take(budget)
            .ToListAsync(cancellationToken);

        foreach (var row in cleanup)
        {
            var reason = ended ? WaitlistReason.DealEnded : row.Eligible && row.Allocated >= deal.CustomerLimit
                ? WaitlistReason.CustomerLimitReached : WaitlistReason.CustomerIneligible;
            EndParticipation(deal, inventory, row.Entry, cutoff, reason);
        }

        var changed = cleanup.Count;
        if (ended || changed == budget || inventory.AvailableStock == 0 || cutoff < deal.GoLiveAt || deal.Status == DealStatus.Draft)
        {
            return changed;
        }

        if (changed != 0)
        {
            await database.SaveChangesAsync(cancellationToken);
        }

        var candidates = await active.Where(entry => entry.Status == WaitlistStatus.Waiting)
            .OrderBy(entry => entry.CreatedAt).ThenBy(entry => entry.QueueSequence).Take(budget - changed)
            .Select(entry => new
            {
                Entry = entry,
                Eligible = EligibleCustomers.Contains(entry.CustomerId),
                Quantity = CountedReservations.Where(item => item.DealId == deal.Id && item.CustomerId == entry.CustomerId)
                    .Sum(item => (long)item.Quantity)
            }).ToListAsync(cancellationToken);

        foreach (var candidate in candidates)
        {
            var now = await database.DatabaseTimeAsync(cancellationToken);
            if (inventory.AvailableStock == 0 || now >= deal.EndAt)
                break;

            var entry = candidate.Entry;
            if (!candidate.Eligible || candidate.Quantity >= deal.CustomerLimit)
            {
                entry.Cancel(now, candidate.Eligible ? WaitlistReason.CustomerLimitReached : WaitlistReason.CustomerIneligible);
            }
            else
            {
                var expiresAt = now.AddSeconds(options.Value.OfferDurationSeconds);
                entry.Offer(now, expiresAt < deal.EndAt ? expiresAt : deal.EndAt);
                AppendMovement(deal, inventory, entry, StockMovementType.WaitlistOffer, inventory.Reserve(1, now),
                    null, "Allocated one unit to the next waitlist customer", now);
            }
            changed++;
        }

        return changed;
    }

    internal void EndParticipation(Deal deal, DealInventory inventory, WaitlistEntry entry,
        DateTimeOffset now, WaitlistReason reason, Guid? actor = null)
    {
        var offered = entry.Status == WaitlistStatus.Offered;
        if (offered && now >= entry.OfferExpiresAt)
            entry.Expire(now, now >= deal.EndAt ? WaitlistReason.DealEnded : WaitlistReason.OfferExpired);
        else
            entry.Cancel(now, reason);

        if (offered)
        {
            AppendMovement(deal, inventory, entry, StockMovementType.WaitlistRelease, inventory.Release(1, now),
                actor, $"Released a waitlist allocation ({entry.Reason})", now);
        }
    }

    internal void AppendMovement(Deal deal, DealInventory inventory, WaitlistEntry entry, StockMovementType movement,
        InventoryDelta delta, Guid? actor, string reason, DateTimeOffset now)
    {
        database.StockLedgerEntries.Add(StockLedgerEntry.Create(Guid.NewGuid(), deal.Id, entry.ReservationId, actor,
            actor is null ? ActorType.System : ActorType.User, movement, delta, reason, now, entry.Id));
        deal.RefreshStatus(inventory.AvailableStock, now);
    }
}
