using System.Data;
using DealDrop.Application.Accounts;
using DealDrop.Application.Reservations;
using DealDrop.Domain.Common;
using DealDrop.Domain.Deals;
using DealDrop.Domain.Inventory;
using DealDrop.Domain.Reservations;
using DealDrop.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace DealDrop.Infrastructure.Persistence;

internal static class PostgresTransactions
{
    internal static async Task<T> InTransactionAsync<T>(this DealDropDbContext database, ILogger logger,
        Func<Task<T>> action, CancellationToken cancellationToken)
    {
        const int maxAttempts = 3;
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
            catch (Exception exception) when (attempt < maxAttempts && IsRolledBackConcurrencyFailure(exception))
            {
                logger.LogWarning("Retrying rolled back transaction after concurrency failure, attempt {Attempt}", attempt);
                await Task.Delay(TimeSpan.FromMilliseconds(20 * attempt), cancellationToken);
            }
            finally
            {
                database.ChangeTracker.Clear();
            }
        }
    }

    internal static Task<DateTimeOffset> DatabaseTimeAsync(this DealDropDbContext database, CancellationToken cancellationToken) =>
        database.Database.SqlQuery<DateTimeOffset>($"SELECT clock_timestamp() AS \"Value\"").SingleAsync(cancellationToken);

    internal static Task<Deal?> LockDealAsync(this DealDropDbContext database, Guid id, bool skipLocked,
        CancellationToken cancellationToken) =>
        (skipLocked
            ? database.Deals.FromSql($"SELECT * FROM public.deals WHERE id = {id} FOR UPDATE SKIP LOCKED")
            : database.Deals.FromSql($"SELECT * FROM public.deals WHERE id = {id} FOR UPDATE"))
        .SingleOrDefaultAsync(cancellationToken);

    internal static Task<DealInventory> ReadInventoryAsync(this DealDropDbContext database, Guid id,
        CancellationToken cancellationToken) =>
        database.DealInventories.SingleAsync(inventory => inventory.DealId == id, cancellationToken);

    internal static async Task<IdempotencyRecord> ClaimKeyAsync(this DealDropDbContext database, Guid userId,
        string operation, string key, string fingerprint, CancellationToken cancellationToken)
    {
        // The unique key serializes first submissions. READ COMMITTED lets the next statement see the winner.
        await database.Database.ExecuteSqlAsync($"""
            INSERT INTO public.idempotency_records
                (id, user_id, operation, idempotency_key, request_fingerprint, created_at)
            VALUES ({Guid.NewGuid()}, {userId}, {operation}, {key}, {fingerprint}, clock_timestamp())
            ON CONFLICT (user_id, operation, idempotency_key) DO NOTHING
            """, cancellationToken);
        return await database.LockKeyAsync(userId, operation, key, cancellationToken);
    }

    internal static Task<IdempotencyRecord> LockKeyAsync(this DealDropDbContext database, Guid userId,
        string operation, string key, CancellationToken cancellationToken) =>
        database.IdempotencyRecords.FromSql($"""
            SELECT * FROM public.idempotency_records
            WHERE user_id = {userId} AND operation = {operation} AND idempotency_key = {key}
            FOR UPDATE
            """).SingleAsync(cancellationToken);

    internal static Task<Reservation?> LockReservationAsync(this DealDropDbContext database, Guid dealId,
        Guid id, bool skipLocked, CancellationToken cancellationToken) =>
        (skipLocked
            ? database.Reservations.FromSql($"SELECT * FROM public.reservations WHERE id = {id} AND deal_id = {dealId} FOR UPDATE SKIP LOCKED")
            : database.Reservations.FromSql($"SELECT * FROM public.reservations WHERE id = {id} AND deal_id = {dealId} FOR UPDATE"))
        .SingleOrDefaultAsync(cancellationToken);

    internal static async Task<DateTimeOffset> RequireCustomerAsync(this DealDropDbContext database,
        ActiveSession actor, CancellationToken cancellationToken)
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

    internal static void AppendReservationHistory(this DealDropDbContext database, Reservation reservation,
        ReservationStatus? previous, Guid? actor, string reason, DateTimeOffset now) =>
        database.ReservationStatusHistories.Add(ReservationStatusHistory.Create(Guid.NewGuid(), reservation.Id,
            previous, reservation.Status, actor, actor is null ? ActorType.System : ActorType.User, reason, now));

    internal static void AppendReservationMovement(this DealDropDbContext database, Deal deal, DealInventory inventory,
        Reservation reservation, ReservationStatus? previous, StockMovementType movement, InventoryDelta delta,
        Guid? actor, string reason, DateTimeOffset now)
    {
        database.StockLedgerEntries.Add(StockLedgerEntry.Create(Guid.NewGuid(), deal.Id, reservation.Id,
            actor, actor is null ? ActorType.System : ActorType.User, movement, delta, reason, now));
        database.AppendReservationHistory(reservation, previous, actor, reason, now);
        deal.RefreshStatus(inventory.AvailableStock, now);
    }

    internal static async Task LockSessionAsync(this DealDropDbContext database, Guid userId, Guid sessionId,
        CancellationToken cancellationToken)
    {
        // Account changes lock the user before touching its sessions.
        await database.Database.SqlQuery<Guid>(
            $"SELECT id AS \"Value\" FROM public.users WHERE id = {userId} FOR SHARE")
            .SingleOrDefaultAsync(cancellationToken);
        await database.Database.SqlQuery<Guid>(
            $"SELECT id AS \"Value\" FROM public.sessions WHERE id = {sessionId} AND user_id = {userId} FOR SHARE")
            .SingleOrDefaultAsync(cancellationToken);
    }

    internal static async Task<(bool Valid, string? Role)> ReadLockedSessionAsync(this DealDropDbContext database,
        Guid userId, Guid sessionId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var valid = await (from session in database.Sessions
                           join user in database.Users on session.UserId equals user.Id
                           where session.Id == sessionId && user.Id == userId && user.IsActive &&
                                 session.RevokedAt == null && session.ExpiresAt > now
                           select session.Id).AnyAsync(cancellationToken);
        if (!valid)
        {
            return (false, null);
        }

        var roleName = await (from membership in database.UserRoles
                              join role in database.Roles on membership.RoleId equals role.Id
                              where membership.UserId == userId
                              select role.Name).SingleOrDefaultAsync(cancellationToken);
        return (true, roleName);
    }

    private static bool IsRolledBackConcurrencyFailure(Exception? exception) =>
        exception is PostgresException { SqlState: PostgresErrorCodes.DeadlockDetected or PostgresErrorCodes.SerializationFailure } ||
        (exception?.InnerException is { } inner && IsRolledBackConcurrencyFailure(inner));
}
