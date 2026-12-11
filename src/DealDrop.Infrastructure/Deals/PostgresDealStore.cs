using DealDrop.Application.Accounts;
using DealDrop.Application.Analytics;
using DealDrop.Application.Deals;
using DealDrop.Domain.Deals;
using DealDrop.Domain.Inventory;
using DealDrop.Infrastructure.Persistence;
using DealDrop.Infrastructure.Waitlist;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace DealDrop.Infrastructure.Deals;

internal sealed partial class PostgresDealStore(DealDropDbContext database, ILogger<PostgresDealStore> logger,
    WaitlistAllocation waitlist)
    : IDealStore, IDealLifecycleProcessor, IAnalyticsStore
{
    public async Task<DealPage<DealSnapshot>> ListAsync(DealPaging paging, DealActor? actor,
        CancellationToken cancellationToken)
    {
        var now = await database.DatabaseTimeAsync(cancellationToken);
        var deals = VisibleDeals(actor, now);
        var query = from deal in deals
                    join inventory in database.DealInventories.AsNoTracking() on deal.Id equals inventory.DealId
                    where actor != null || paging.IncludeSoldOut || inventory.AvailableStock > 0 ||
                        (deal.Status == DealStatus.Scheduled && deal.GoLiveAt > now)
                    select new { Deal = deal, Inventory = inventory };

        var count = await query.CountAsync(cancellationToken);
        var rows = await query.OrderBy(row => row.Deal.GoLiveAt).ThenBy(row => row.Deal.Id)
            .Skip(paging.Offset).Take(paging.PageSize).ToListAsync(cancellationToken);
        return new DealPage<DealSnapshot>(rows.Select(row => new DealSnapshot(row.Deal, row.Inventory, now)).ToArray(),
            paging.Page, paging.PageSize, count);
    }

    public async Task<DealSnapshot> GetAsync(Guid id, DealActor? actor, CancellationToken cancellationToken)
    {
        var now = await database.DatabaseTimeAsync(cancellationToken);
        var row = await (from deal in VisibleDeals(actor, now)
                         join inventory in database.DealInventories.AsNoTracking() on deal.Id equals inventory.DealId
                         where deal.Id == id
                         select new { Deal = deal, Inventory = inventory }).SingleOrDefaultAsync(cancellationToken);
        return row is null ? throw DealException.Missing() : new DealSnapshot(row.Deal, row.Inventory, now);
    }

    public async Task<LedgerPageDto> LedgerAsync(Guid id, DealActor actor, DealPaging paging,
        CancellationToken cancellationToken)
    {
        var deal = await (from item in StaffDeals(actor)
                          join inventory in database.DealInventories on item.Id equals inventory.DealId
                          where item.Id == id
                          select new
                          {
                              item.Title,
                              Inventory = new InventoryDto(item.Id, inventory.TotalStock, inventory.AvailableStock,
                                  inventory.HeldStock, inventory.SoldStock, inventory.UpdatedAt)
                          }).SingleOrDefaultAsync(cancellationToken) ?? throw DealException.Missing();

        var query = database.StockLedgerEntries.AsNoTracking().Where(entry => entry.DealId == id);
        var count = await query.CountAsync(cancellationToken);
        var rows = await query.OrderBy(entry => entry.CreatedAt).ThenBy(entry => entry.Id)
            .Skip(paging.Offset).Take(paging.PageSize)
            .Select(entry => new
            {
                Entry = entry,
                ActorName = database.Users.Where(user => user.Id == entry.ActorUserId)
                    .Select(user => user.FullName).FirstOrDefault(),
                ActorRole = (from membership in database.UserRoles
                             join role in database.Roles on membership.RoleId equals role.Id
                             where membership.UserId == entry.ActorUserId
                             select role.Name).FirstOrDefault()
            }).ToListAsync(cancellationToken);
        return new LedgerPageDto(rows.Select(row => new LedgerEntryDto(row.Entry.Id, row.Entry.DealId,
            row.Entry.ReservationId, row.Entry.ActorUserId, row.Entry.ActorType.ToString(), row.Entry.MovementType.ToString(),
            row.Entry.TotalDelta, row.Entry.AvailableDelta, row.Entry.HeldDelta, row.Entry.SoldDelta, row.Entry.Reason,
            row.Entry.CreatedAt) { ActorName = row.ActorName, ActorRole = row.ActorRole,
                WaitlistEntryId = row.Entry.WaitlistEntryId }).ToArray(),
            paging.Page, paging.PageSize, count, deal.Title, deal.Inventory);
    }

    public async Task<DealSnapshot> CreateAsync(DealActor actor,
        Func<DateTimeOffset, (Deal Deal, DealInventory Inventory, StockLedgerEntry Entry)> create,
        CancellationToken cancellationToken)
    {
        var result = await database.InTransactionAsync(logger, async () =>
        {
            await database.LockSessionAsync(actor.UserId, actor.SessionId, cancellationToken);
            var now = await database.DatabaseTimeAsync(cancellationToken);
            var (valid, role) = await database.ReadLockedSessionAsync(actor.UserId, actor.SessionId, now, cancellationToken);
            if (!valid)
            {
                throw new DealException(401, "UNAUTHENTICATED", "The session is no longer valid.");
            }

            RequireStaff(role);
            var (deal, inventory, entry) = create(now);
            AddDeal(deal, inventory, entry);
            return new DealSnapshot(deal, inventory, now);
        }, cancellationToken);
        logger.LogInformation("Staff account {ActorId} created deal {DealId}", actor.UserId, result.Deal.Id);
        return result;
    }

    public async Task<DealSnapshot> ChangeAsync(Guid id, DealActor actor, bool adminOnly,
        Func<DealSnapshot, StockLedgerEntry?> change, CancellationToken cancellationToken)
    {
        var result = await database.InTransactionAsync(logger, async () =>
        {
            var deal = await database.LockDealAsync(id, skipLocked: false, cancellationToken) ?? throw DealException.Missing();
            await database.LockSessionAsync(actor.UserId, actor.SessionId, cancellationToken);
            var now = await database.DatabaseTimeAsync(cancellationToken);
            var (valid, role) = await database.ReadLockedSessionAsync(actor.UserId, actor.SessionId, now, cancellationToken);
            if (!valid)
            {
                throw new DealException(401, "UNAUTHENTICATED", "The session is no longer valid.");
            }

            RequireStaff(role);
            if (adminOnly && role != BusinessRoles.Admin)
            {
                throw Forbidden();
            }

            if (!DealActor.CanManage(actor.UserId, role, deal.CreatedByUserId))
            {
                throw DealException.Missing();
            }

            var inventory = await database.ReadInventoryAsync(id, cancellationToken);
            var snapshot = new DealSnapshot(deal, inventory, now);
            if (change(snapshot) is { } entry)
            {
                database.StockLedgerEntries.Add(entry);
                if (entry.AvailableDelta > 0)
                    await waitlist.AfterReleaseAsync(deal, inventory, cancellationToken);
            }

            return snapshot;
        }, cancellationToken);
        logger.LogInformation("Staff account {ActorId} changed deal {DealId}, status {DealStatus}, stock adjustment {StockAdjustment}",
            actor.UserId, id, result.Deal.Status, adminOnly);
        return result;
    }

    public async Task<int> ProcessDueAsync(int batchSize, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(batchSize, 1000);
        var cutoff = await database.DatabaseTimeAsync(cancellationToken);
        var candidates = await (from deal in database.Deals.AsNoTracking()
                                join inventory in database.DealInventories.AsNoTracking()
                                    on deal.Id equals inventory.DealId
                                where deal.Status != DealStatus.Draft && deal.Status != DealStatus.Ended &&
                                      (deal.EndAt <= cutoff ||
                                       (deal.Status == DealStatus.Scheduled && deal.GoLiveAt <= cutoff) ||
                                       (deal.Status == DealStatus.Live && inventory.AvailableStock == 0) ||
                                       (deal.Status == DealStatus.SoldOut && inventory.AvailableStock > 0))
                                orderby deal.EndAt, deal.Id
                                select deal.Id).Take(batchSize).ToListAsync(cancellationToken);

        var changed = 0;
        foreach (var id in candidates)
        {
            var status = await database.InTransactionAsync<DealStatus?>(logger, async () =>
            {
                var deal = await database.LockDealAsync(id, skipLocked: true, cancellationToken);
                if (deal is null)
                {
                    return null;
                }

                var inventory = await database.ReadInventoryAsync(id, cancellationToken);
                var now = await database.DatabaseTimeAsync(cancellationToken);
                return deal.RefreshStatus(inventory.AvailableStock, now) ? deal.Status : null;
            }, cancellationToken);

            if (status is not null)
            {
                changed++;
                logger.LogDebug("Lifecycle processed deal {DealId} to status {DealStatus}", id, status);
            }
        }

        return changed;
    }

    private IQueryable<Deal> VisibleDeals(DealActor? actor, DateTimeOffset now) =>
        actor is { } staff
            ? StaffDeals(staff)
            : database.Deals.AsNoTracking().Where(deal =>
                deal.Status != DealStatus.Draft && deal.Status != DealStatus.Ended && deal.EndAt > now);

    private IQueryable<Deal> StaffDeals(DealActor actor)
    {
        var owner = StaffOwnerFilter(actor);
        var query = database.Deals.AsNoTracking();
        return owner is null ? query : query.Where(deal => deal.CreatedByUserId == owner.Value);
    }

    private static Guid? StaffOwnerFilter(DealActor actor)
    {
        RequireStaff(actor.Role);
        return actor.Role == BusinessRoles.Admin ? null : actor.UserId;
    }

    private void AddDeal(Deal deal, DealInventory inventory, StockLedgerEntry entry)
    {
        database.Deals.Add(deal);
        database.DealInventories.Add(inventory);
        database.StockLedgerEntries.Add(entry);
    }

    private static void RequireStaff(string? role)
    {
        if (role is not (BusinessRoles.Admin or BusinessRoles.DealManager))
        {
            throw Forbidden();
        }
    }

    private static DealException Forbidden() => new(403, "FORBIDDEN", "Access forbidden.");
}
