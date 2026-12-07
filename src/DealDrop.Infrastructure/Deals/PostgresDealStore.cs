using System.Data;
using DealDrop.Application.Accounts;
using DealDrop.Application.Deals;
using DealDrop.Domain.Deals;
using DealDrop.Domain.Inventory;
using DealDrop.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace DealDrop.Infrastructure.Deals;

internal sealed partial class PostgresDealStore(DealDropDbContext database, ILogger<PostgresDealStore> logger)
    : IDealStore, IDealLifecycleProcessor
{
    private const int LifecycleBatchSize = 100;
    private const int MaxAttempts = 3;

    public async Task<DealPage<DealSnapshot>> ListAsync(DealPaging paging, DealActor? actor,
        CancellationToken cancellationToken)
    {
        var now = await DatabaseTimeAsync(cancellationToken);
        var deals = VisibleDeals(actor, now);
        var query = from deal in deals
                    join inventory in database.DealInventories.AsNoTracking() on deal.Id equals inventory.DealId
                    where actor != null || inventory.AvailableStock > 0 ||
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
        var now = await DatabaseTimeAsync(cancellationToken);
        var row = await (from deal in VisibleDeals(actor, now)
                         join inventory in database.DealInventories.AsNoTracking() on deal.Id equals inventory.DealId
                         where deal.Id == id
                         select new { Deal = deal, Inventory = inventory }).SingleOrDefaultAsync(cancellationToken);
        return row is null ? throw DealException.Missing() : new DealSnapshot(row.Deal, row.Inventory, now);
    }

    public async Task<DealPage<LedgerEntryDto>> LedgerAsync(Guid id, DealActor actor, DealPaging paging,
        CancellationToken cancellationToken)
    {
        if (!await StaffDeals(actor).AnyAsync(deal => deal.Id == id, cancellationToken))
        {
            throw DealException.Missing();
        }

        var query = database.StockLedgerEntries.AsNoTracking().Where(entry => entry.DealId == id);
        var count = await query.CountAsync(cancellationToken);
        var rows = await query.OrderBy(entry => entry.CreatedAt).ThenBy(entry => entry.Id)
            .Skip(paging.Offset).Take(paging.PageSize).ToListAsync(cancellationToken);
        return new DealPage<LedgerEntryDto>(rows.Select(entry => new LedgerEntryDto(entry.Id, entry.DealId,
            entry.ReservationId, entry.ActorUserId, entry.ActorType.ToString(), entry.MovementType.ToString(),
            entry.TotalDelta, entry.AvailableDelta, entry.HeldDelta, entry.SoldDelta, entry.Reason, entry.CreatedAt)).ToArray(),
            paging.Page, paging.PageSize, count);
    }

    public async Task<DealSnapshot> CreateAsync(DealActor actor,
        Func<DateTimeOffset, (Deal Deal, DealInventory Inventory, StockLedgerEntry Entry)> create,
        CancellationToken cancellationToken)
    {
        var result = await InTransactionAsync(async () =>
        {
            await LockActorAsync(actor, cancellationToken);
            var now = await DatabaseTimeAsync(cancellationToken);
            var role = await RequireCurrentActorAsync(actor, now, cancellationToken);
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
        var result = await InTransactionAsync(async () =>
        {
            var deal = await LockDealAsync(id, skipLocked: false, cancellationToken) ?? throw DealException.Missing();
            await LockActorAsync(actor, cancellationToken);
            var now = await DatabaseTimeAsync(cancellationToken);
            var role = await RequireCurrentActorAsync(actor, now, cancellationToken);
            RequireStaff(role);
            if (adminOnly && role != BusinessRoles.Admin)
            {
                throw Forbidden();
            }

            if (!DealActor.CanManage(actor.UserId, role, deal.CreatedByUserId))
            {
                throw DealException.Missing();
            }

            var inventory = await ReadInventoryAsync(id, cancellationToken);
            var snapshot = new DealSnapshot(deal, inventory, now);
            if (change(snapshot) is { } entry)
            {
                database.StockLedgerEntries.Add(entry);
            }

            return snapshot;
        }, cancellationToken);
        logger.LogInformation("Staff account {ActorId} changed deal {DealId}, status {DealStatus}, stock adjustment {StockAdjustment}",
            actor.UserId, id, result.Deal.Status, adminOnly);
        return result;
    }

    public async Task<int> ProcessDueAsync(CancellationToken cancellationToken)
    {
        var cutoff = await DatabaseTimeAsync(cancellationToken);
        var candidates = await (from deal in database.Deals.AsNoTracking()
                                join inventory in database.DealInventories.AsNoTracking()
                                    on deal.Id equals inventory.DealId
                                where deal.Status != DealStatus.Draft && deal.Status != DealStatus.Ended &&
                                      (deal.EndAt <= cutoff ||
                                       (deal.Status == DealStatus.Scheduled && deal.GoLiveAt <= cutoff) ||
                                       (deal.Status == DealStatus.Live && inventory.AvailableStock == 0) ||
                                       (deal.Status == DealStatus.SoldOut && inventory.AvailableStock > 0))
                                orderby deal.EndAt, deal.Id
                                select deal.Id).Take(LifecycleBatchSize).ToListAsync(cancellationToken);

        var changed = 0;
        foreach (var id in candidates)
        {
            var status = await InTransactionAsync<DealStatus?>(async () =>
            {
                var deal = await LockDealAsync(id, skipLocked: true, cancellationToken);
                if (deal is null)
                {
                    return null;
                }

                var inventory = await ReadInventoryAsync(id, cancellationToken);
                var now = await DatabaseTimeAsync(cancellationToken);
                return deal.RefreshStatus(inventory.AvailableStock, now) ? deal.Status : null;
            }, cancellationToken);

            if (status is not null)
            {
                changed++;
                logger.LogInformation("Lifecycle processed deal {DealId} to status {DealStatus}", id, status);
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
        RequireStaff(actor.Role);
        var query = database.Deals.AsNoTracking();
        return actor.Role == BusinessRoles.Admin ? query : query.Where(deal => deal.CreatedByUserId == actor.UserId);
    }

    private Task<Deal?> LockDealAsync(Guid id, bool skipLocked, CancellationToken cancellationToken) =>
        (skipLocked
            ? database.Deals.FromSql($"SELECT * FROM public.deals WHERE id = {id} FOR UPDATE SKIP LOCKED")
            : database.Deals.FromSql($"SELECT * FROM public.deals WHERE id = {id} FOR UPDATE"))
        .SingleOrDefaultAsync(cancellationToken);

    private Task<DealInventory> ReadInventoryAsync(Guid id, CancellationToken cancellationToken) =>
        database.DealInventories.SingleAsync(inventory => inventory.DealId == id, cancellationToken);

    private Task<DateTimeOffset> DatabaseTimeAsync(CancellationToken cancellationToken) =>
        database.Database.SqlQuery<DateTimeOffset>($"SELECT clock_timestamp() AS \"Value\"").SingleAsync(cancellationToken);

    private async Task LockActorAsync(DealActor actor, CancellationToken cancellationToken)
    {
        // Account changes lock the user before touching sessions. Deal writers keep that order after the deal lock.
        await database.Database.SqlQuery<Guid>(
            $"SELECT id AS \"Value\" FROM public.users WHERE id = {actor.UserId} FOR SHARE")
            .SingleOrDefaultAsync(cancellationToken);
        await database.Database.SqlQuery<Guid>(
            $"SELECT id AS \"Value\" FROM public.sessions WHERE id = {actor.SessionId} AND user_id = {actor.UserId} FOR SHARE")
            .SingleOrDefaultAsync(cancellationToken);
    }

    private async Task<string?> RequireCurrentActorAsync(DealActor actor, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var valid = await (from session in database.Sessions
                           join user in database.Users on session.UserId equals user.Id
                           where session.Id == actor.SessionId && user.Id == actor.UserId && user.IsActive &&
                                 session.RevokedAt == null && session.ExpiresAt > now
                           select session.Id).AnyAsync(cancellationToken);
        if (!valid)
        {
            throw new DealException(401, "UNAUTHENTICATED", "The session is no longer valid.");
        }

        return await (from membership in database.UserRoles
                      join role in database.Roles on membership.RoleId equals role.Id
                      where membership.UserId == actor.UserId
                      select role.Name).SingleOrDefaultAsync(cancellationToken);
    }

    private void AddDeal(Deal deal, DealInventory inventory, StockLedgerEntry entry)
    {
        database.Deals.Add(deal);
        database.DealInventories.Add(inventory);
        database.StockLedgerEntries.Add(entry);
    }

    private async Task<T> InTransactionAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted,
                    cancellationToken);
                var result = await action();
                await database.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return result;
            }
            catch (Exception exception) when (attempt < MaxAttempts && IsRolledBackConcurrencyFailure(exception))
            {
                logger.LogWarning("Retrying rolled back deal transaction after concurrency failure, attempt {Attempt}", attempt);
                await Task.Delay(TimeSpan.FromMilliseconds(20 * attempt), cancellationToken);
            }
            finally
            {
                database.ChangeTracker.Clear();
            }
        }
    }

    private static bool IsRolledBackConcurrencyFailure(Exception? exception) =>
        exception is PostgresException { SqlState: PostgresErrorCodes.DeadlockDetected or PostgresErrorCodes.SerializationFailure } ||
        (exception?.InnerException is { } inner && IsRolledBackConcurrencyFailure(inner));

    private static void RequireStaff(string? role)
    {
        if (role is not (BusinessRoles.Admin or BusinessRoles.DealManager))
        {
            throw Forbidden();
        }
    }

    private static DealException Forbidden() => new(403, "FORBIDDEN", "Access forbidden.");
}
