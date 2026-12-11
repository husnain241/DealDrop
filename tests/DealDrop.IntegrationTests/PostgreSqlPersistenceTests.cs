using System.Text.Json;
using DealDrop.Domain.Common;
using DealDrop.Domain.Deals;
using DealDrop.Domain.Inventory;
using DealDrop.Domain.Orders;
using DealDrop.Domain.Payments;
using DealDrop.Domain.Reservations;
using DealDrop.Domain.Waitlist;
using DealDrop.Infrastructure.Persistence;
using DealDrop.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace DealDrop.IntegrationTests;

public sealed class PostgreSqlPersistenceTests(PostgreSqlFixture fixture) : IClassFixture<PostgreSqlFixture>
{
    private const int InitialStock = 10;
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 7, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task InitialMigrationAppliesToAnEmptyPostgreSql17Database()
    {
        await using var migration = fixture.CreateMigrationContext();

        var version = await migration.Database.SqlQueryRaw<int>(
            "SELECT current_setting('server_version_num')::int AS \"Value\"").SingleAsync();

        Assert.InRange(version, 170000, 179999);
        Assert.Contains(await migration.Database.GetAppliedMigrationsAsync(),
            name => name.EndsWith("_InitialDealDropSchema", StringComparison.Ordinal));
        Assert.Empty(await migration.Database.GetPendingMigrationsAsync());
        Assert.False(migration.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task WaitlistSchemaEnforcesActiveParticipationAndReservationOwnership()
    {
        await using var database = fixture.CreateRuntimeContext();
        var (deal, _) = await AddDealAsync(database);
        var other = CreateUser();
        var reservation = CreateReservation(deal);
        var unlinkedReservation = CreateReservation(deal);
        var firstEntry = WaitlistEntry.Join(Guid.NewGuid(), deal.Id, reservation.CustomerId, Now);
        database.AddRange(other, reservation, unlinkedReservation, firstEntry);
        await database.SaveChangesAsync();
        Assert.True(firstEntry.QueueSequence > 0);

        var duplicate = WaitlistEntry.Join(Guid.NewGuid(), deal.Id, firstEntry.CustomerId, Now);
        await RejectSaveAsync(database, PostgresErrorCodes.UniqueViolation, duplicate);
        await RejectSqlAsync(database, PostgresErrorCodes.CheckViolation,
            $"UPDATE waitlist_entries SET status = 'Offered' WHERE id = {firstEntry.Id}");

        var now = Now.AddSeconds(1);
        firstEntry.Offer(now, now.AddMinutes(5));
        firstEntry.Claim(reservation.Id, now);
        await database.SaveChangesAsync();
        await RejectSaveAsync(database, PostgresErrorCodes.UniqueViolation, Claimed(reservation.CustomerId, reservation.Id));
        await RejectSaveAsync(database, PostgresErrorCodes.ForeignKeyViolation, Claimed(other.Id, unlinkedReservation.Id));
        await RejectPermissionAsync(database, $"DELETE FROM public.waitlist_entries WHERE id = {firstEntry.Id}");

        WaitlistEntry Claimed(Guid customerId, Guid reservationId)
        {
            var entry = WaitlistEntry.Join(Guid.NewGuid(), deal.Id, customerId, Now);
            entry.Offer(now, now.AddMinutes(5));
            entry.Claim(reservationId, now);
            return entry;
        }
    }

    [Fact]
    public async Task DealAndInventoryRoundTripWithPrivateMembersAndUtcTimestamps()
    {
        await using var database = fixture.CreateRuntimeContext();
        var user = CreateUser();
        var localTime = Now.ToOffset(TimeSpan.FromHours(5));
        var deal = CreateDeal(user.Id, localTime);
        deal.Schedule(localTime.AddMinutes(1));
        var (inventory, _) = DealInventory.Initialize(deal.Id, InitialStock, localTime);
        inventory.Reserve(3, localTime.AddMinutes(2));
        database.AddRange(user, deal, inventory);
        await database.SaveChangesAsync();

        await using var read = fixture.CreateRuntimeContext();
        var storedDeal = await read.Deals.SingleAsync(item => item.Id == deal.Id);
        var storedInventory = await read.DealInventories.SingleAsync(item => item.DealId == deal.Id);

        Assert.Equal(user.Id, storedDeal.CreatedByUserId);
        Assert.Equal(DealStatus.Scheduled, storedDeal.Status);
        Assert.Equal("Test deal", storedDeal.Title);
        Assert.Equal(12.50m, storedDeal.DealPrice);
        Assert.Equal(Now, storedDeal.CreatedAt);
        Assert.Equal(TimeSpan.Zero, storedDeal.CreatedAt.Offset);
        Assert.Equal(Now.AddMinutes(1), storedDeal.UpdatedAt);
        Assert.Equal(TimeSpan.Zero, storedDeal.UpdatedAt.Offset);
        Assert.Equal(InitialStock, storedInventory.TotalStock);
        Assert.Equal(7, storedInventory.AvailableStock);
        Assert.Equal(3, storedInventory.HeldStock);
        Assert.Equal(0, storedInventory.SoldStock);
        Assert.Equal(Now.AddMinutes(2), storedInventory.UpdatedAt);
        Assert.Equal(TimeSpan.Zero, storedInventory.UpdatedAt.Offset);
    }

    [Fact]
    public async Task InventoryRequiresAnExistingDealAndIsUniquePerDeal()
    {
        await using var database = fixture.CreateRuntimeContext();
        var (deal, _) = await AddDealAsync(database);

        await RejectSqlAsync(database, PostgresErrorCodes.ForeignKeyViolation,
            $"""
            INSERT INTO deal_inventory (deal_id, total_stock, available_stock, held_stock, sold_stock, updated_at)
            VALUES ({Guid.NewGuid()}, 0, 0, 0, 0, {Now})
            """);
        await RejectSqlAsync(database, PostgresErrorCodes.UniqueViolation,
            $"""
            INSERT INTO deal_inventory (deal_id, total_stock, available_stock, held_stock, sold_stock, updated_at)
            VALUES ({deal.Id}, 0, 0, 0, 0, {Now})
            """);
    }

    [Fact]
    public async Task NormalizedEmailAndUserRoleAreUnique()
    {
        await using var database = fixture.CreateRuntimeContext();
        var user = CreateUser();
        var admin = new IdentityRole<Guid>("Admin") { Id = Guid.NewGuid(), NormalizedName = "ADMIN" };
        var customer = new IdentityRole<Guid>("Customer") { Id = Guid.NewGuid(), NormalizedName = "CUSTOMER" };
        database.AddRange(user, admin, customer, new IdentityUserRole<Guid> { UserId = user.Id, RoleId = admin.Id });
        await database.SaveChangesAsync();

        var duplicate = CreateUser();
        duplicate.Email = user.Email!.ToUpperInvariant();
        duplicate.NormalizedEmail = user.NormalizedEmail;
        await RejectSaveAsync(database, PostgresErrorCodes.UniqueViolation, duplicate);

        await RejectSaveAsync(database, PostgresErrorCodes.UniqueViolation,
            new IdentityUserRole<Guid> { UserId = user.Id, RoleId = customer.Id });
    }

    [Fact]
    public async Task InvalidDealStatusPricesAndStockBalancesAreRejectedByPostgreSql()
    {
        await using var database = fixture.CreateRuntimeContext();
        var (deal, _) = await AddDealAsync(database);

        await RejectSqlAsync(database, PostgresErrorCodes.CheckViolation,
            $"UPDATE deals SET status = 'Invalid' WHERE id = {deal.Id}");
        await RejectSqlAsync(database, PostgresErrorCodes.CheckViolation,
            $"UPDATE deals SET deal_price = 0 WHERE id = {deal.Id}");
        await RejectSqlAsync(database, PostgresErrorCodes.CheckViolation,
            $"UPDATE deals SET deal_price = original_price WHERE id = {deal.Id}");
        await RejectSqlAsync(database, PostgresErrorCodes.CheckViolation,
            $"UPDATE deal_inventory SET available_stock = available_stock + 1 WHERE deal_id = {deal.Id}");
        await RejectSqlAsync(database, PostgresErrorCodes.CheckViolation,
            $"UPDATE deal_inventory SET sold_stock = -1, available_stock = total_stock + 1 WHERE deal_id = {deal.Id}");
    }

    [Fact]
    public async Task SessionsAndScopedIdempotencyRecordsCanBePersisted()
    {
        await using var database = fixture.CreateRuntimeContext();
        var user = CreateUser();
        var anotherUser = CreateUser();
        var session = new Session
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            SessionTokenHash = new string('A', 64),
            CreatedAt = Now,
            ExpiresAt = Now.AddHours(1)
        };
        var record = CreateIdempotencyRecord(user.Id, "Reserve");
        database.AddRange(user, anotherUser, session, record,
            CreateIdempotencyRecord(anotherUser.Id, "Reserve"), CreateIdempotencyRecord(user.Id, "Pay"));
        await database.SaveChangesAsync();

        await RejectSaveAsync(database, PostgresErrorCodes.UniqueViolation, CreateIdempotencyRecord(user.Id, "Reserve"));

        await using var read = fixture.CreateRuntimeContext();
        var storedSession = await read.Sessions.SingleAsync(item => item.Id == session.Id);
        var storedRecord = await read.IdempotencyRecords.SingleAsync(item => item.Id == record.Id);
        Assert.Equal(session.SessionTokenHash, storedSession.SessionTokenHash);
        Assert.Equal(session.ExpiresAt, storedSession.ExpiresAt);
        Assert.Null(storedSession.RevokedAt);
        Assert.Equal(201, storedRecord.ResponseStatus);
        Assert.NotNull(storedRecord.ResponseBody);
        using var response = JsonDocument.Parse(storedRecord.ResponseBody);
        Assert.Equal("Held", response.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task SeparatePartialIndexesPermitOnlyOnePendingAndOneApprovedPayment()
    {
        await using var database = fixture.CreateRuntimeContext();
        var (deal, _) = await AddDealAsync(database);
        var reservation = CreateReservation(deal);
        var approved = CreateApprovedPayment(reservation);
        var pending = CreatePayment(reservation);
        var declined = CreatePayment(reservation);
        declined.Decline(Now.AddMinutes(1));
        var anotherDeclined = CreatePayment(reservation);
        anotherDeclined.Decline(Now.AddMinutes(1));
        database.AddRange(reservation, approved, pending, declined, anotherDeclined);
        await database.SaveChangesAsync();

        await RejectSaveAsync(database, PostgresErrorCodes.UniqueViolation, CreatePayment(reservation));
        await RejectSaveAsync(database, PostgresErrorCodes.UniqueViolation, CreateApprovedPayment(reservation));
        var duplicateProviderKey = CreatePayment(reservation, declined.ProviderKey);
        duplicateProviderKey.Decline(Now.AddMinutes(1));
        await RejectSaveAsync(database, PostgresErrorCodes.UniqueViolation, duplicateProviderKey);

        await using var read = fixture.CreateRuntimeContext();
        var attempts = await read.PaymentAttempts.Where(item => item.ReservationId == reservation.Id).ToListAsync();
        Assert.Single(attempts, item => item.Status == PaymentStatus.Approved);
        Assert.Single(attempts, item => item.Status == PaymentStatus.Pending);
        Assert.Equal(2, attempts.Count(item => item.Status == PaymentStatus.Declined));
    }

    [Fact]
    public async Task OrderIsUniquePerReservationAndRequiresAPaymentForThatReservation()
    {
        await using var database = fixture.CreateRuntimeContext();
        var (deal, _) = await AddDealAsync(database);
        var reservation = CreateReservation(deal);
        var otherReservation = CreateReservation(deal);
        reservation.ClaimPayment(Now.AddSeconds(5));
        reservation.ConfirmPayment(Now.AddMinutes(1));
        var approved = CreateApprovedPayment(reservation);
        var declined = CreatePayment(reservation);
        declined.Decline(Now.AddMinutes(1));
        var order = Order.Create(Guid.NewGuid(), reservation, approved, Now.AddMinutes(1));
        database.AddRange(reservation, otherReservation, approved, declined, order);
        await database.SaveChangesAsync();

        await RejectSqlAsync(database, PostgresErrorCodes.UniqueViolation,
            $"""
            INSERT INTO orders (id, reservation_id, payment_attempt_id, total_amount, currency, created_at)
            VALUES ({Guid.NewGuid()}, {reservation.Id}, {declined.Id}, {order.TotalAmount}, {order.Currency}, {Now})
            """);
        await RejectSqlAsync(database, PostgresErrorCodes.ForeignKeyViolation,
            $"""
            INSERT INTO orders (id, reservation_id, payment_attempt_id, total_amount, currency, created_at)
            VALUES ({Guid.NewGuid()}, {otherReservation.Id}, {declined.Id}, {order.TotalAmount}, {order.Currency}, {Now})
            """);

        await using var read = fixture.CreateRuntimeContext();
        var storedOrder = await read.Orders.SingleAsync(item => item.Id == order.Id);
        Assert.Equal(reservation.Id, storedOrder.ReservationId);
        Assert.Equal(approved.Id, storedOrder.PaymentAttemptId);
        Assert.Equal(reservation.TotalAmount, storedOrder.TotalAmount);
    }

    [Fact]
    public async Task LedgerFailureRollsBackInventoryAndLedgerWrites()
    {
        await using var database = fixture.CreateRuntimeContext();
        var (deal, inventory) = await AddDealAsync(database);
        var reservation = CreateReservation(deal);
        database.Add(reservation);
        await database.SaveChangesAsync();

        var ledgerId = Guid.NewGuid();
        await using (var transaction = await database.Database.BeginTransactionAsync())
        {
            var delta = inventory.Reserve(reservation.Quantity, Now);
            database.Add(StockLedgerEntry.Create(ledgerId, deal.Id, reservation.Id, null, ActorType.System,
                StockMovementType.Reserve, delta, "Reserve stock", Now));
            await database.SaveChangesAsync();

            await RejectSqlAsync(database, PostgresErrorCodes.CheckViolation,
                $"""
                INSERT INTO stock_ledger (id, deal_id, reservation_id, actor_type, movement_type,
                    total_delta, available_delta, held_delta, sold_delta, reason, created_at)
                VALUES ({Guid.NewGuid()}, {deal.Id}, {reservation.Id}, 'System', 'Reserve', 0, -3, 2, 0, 'Unbalanced', {Now})
                """);
            await transaction.RollbackAsync();
        }

        await using var read = fixture.CreateRuntimeContext();
        var storedInventory = await read.DealInventories.SingleAsync(item => item.DealId == deal.Id);
        Assert.Equal(InitialStock, storedInventory.AvailableStock);
        Assert.Equal(0, storedInventory.HeldStock);
        Assert.False(await read.StockLedgerEntries.AnyAsync(item => item.Id == ledgerId));
    }

    [Fact]
    public async Task RuntimeCanAppendAuditRowsButCannotChangeThemOrManageSchema()
    {
        await using var migration = fixture.CreateMigrationContext();
        await using (var transaction = await migration.Database.BeginTransactionAsync())
        {
            await migration.Database.ExecuteSqlRawAsync("CREATE TABLE public.migration_probe (id integer)");
            await migration.Database.ExecuteSqlRawAsync("ALTER TABLE public.migration_probe ADD COLUMN name text");
            await migration.Database.ExecuteSqlRawAsync("DROP TABLE public.migration_probe");
            await transaction.RollbackAsync();
        }

        await using var database = fixture.CreateRuntimeContext();
        var (deal, _) = await AddDealAsync(database);
        var reservation = CreateReservation(deal);
        var ledger = StockLedgerEntry.Create(Guid.NewGuid(), deal.Id, null, null, ActorType.System,
            StockMovementType.InitialStock, new InventoryDelta(InitialStock, InitialStock, 0, 0), "Initialize stock", Now);
        var history = ReservationStatusHistory.Create(Guid.NewGuid(), reservation.Id, null, ReservationStatus.Held,
            reservation.CustomerId, ActorType.User, "Create hold", Now);
        database.AddRange(reservation, ledger, history);
        await database.SaveChangesAsync();

        var readLedger = await database.StockLedgerEntries.AsNoTracking().SingleAsync(item => item.Id == ledger.Id);
        var readHistory = await database.ReservationStatusHistories.AsNoTracking().SingleAsync(item => item.Id == history.Id);
        Assert.Equal(InitialStock, readLedger.TotalDelta);
        Assert.Equal(ReservationStatus.Held, readHistory.NewStatus);

        await RejectPermissionAsync(database, $"UPDATE stock_ledger SET reason = 'Edited' WHERE id = {ledger.Id}");
        await RejectPermissionAsync(database, $"DELETE FROM stock_ledger WHERE id = {ledger.Id}");
        await RejectPermissionAsync(database, $"UPDATE reservation_status_history SET reason = 'Edited' WHERE id = {history.Id}");
        await RejectPermissionAsync(database, $"DELETE FROM reservation_status_history WHERE id = {history.Id}");
        await RejectPermissionAsync(database, $"DELETE FROM public.__ef_migrations_history");
        await RejectPermissionAsync(database, $"CREATE TABLE public.runtime_probe (id integer)");
        await RejectPermissionAsync(database, $"CREATE TEMP TABLE runtime_probe (id integer)");
        await RejectPermissionAsync(database, $"ALTER TABLE public.deals ADD COLUMN runtime_probe integer");
        await RejectPermissionAsync(database, $"DROP TABLE public.deals CASCADE");
    }

    private static DealDropUser CreateUser()
    {
        var id = Guid.NewGuid();
        var email = $"{id:N}@example.test";
        return new DealDropUser
        {
            Id = id,
            UserName = email,
            NormalizedUserName = email.ToUpperInvariant(),
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            PasswordHash = "test-only-password-hash",
            FullName = "Test user",
            IsActive = true,
            CreatedAt = Now,
            UpdatedAt = Now
        };
    }

    private static Deal CreateDeal(Guid creator, DateTimeOffset createdAt) => Deal.Create(Guid.NewGuid(), creator,
        "Test deal", "Test description", "https://example.test/image.jpg", 20m, 12.50m, "USD",
        createdAt.AddHours(1), createdAt.AddHours(2), 4, 300, createdAt);

    private static async Task<(Deal Deal, DealInventory Inventory)> AddDealAsync(DealDropDbContext database)
    {
        var user = CreateUser();
        var deal = CreateDeal(user.Id, Now);
        var (inventory, _) = DealInventory.Initialize(deal.Id, InitialStock, Now);
        database.AddRange(user, deal, inventory);
        await database.SaveChangesAsync();
        return (deal, inventory);
    }

    private static Reservation CreateReservation(Deal deal) => Reservation.Create(Guid.NewGuid(), deal.Id,
        deal.CreatedByUserId, 2, deal.DealPrice, deal.Currency, Now, Now.AddMinutes(5));

    private static PaymentAttempt CreatePayment(Reservation reservation, string? providerKey = null) =>
        PaymentAttempt.Create(Guid.NewGuid(), reservation.Id, providerKey ?? Guid.NewGuid().ToString(),
            reservation.TotalAmount, reservation.Currency, "4242", "approved", Now, Now.AddMinutes(1));

    private static PaymentAttempt CreateApprovedPayment(Reservation reservation)
    {
        var payment = CreatePayment(reservation);
        payment.Approve(Now.AddMinutes(1));
        return payment;
    }

    private static IdempotencyRecord CreateIdempotencyRecord(Guid userId, string operation) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        Operation = operation,
        IdempotencyKey = "test-key",
        RequestFingerprint = new string('B', 64),
        ResponseStatus = 201,
        ResponseBody = """{"status":"Held"}""",
        CreatedAt = Now
    };

    private static async Task RejectSaveAsync(DealDropDbContext database, string sqlState, object entity)
    {
        database.Add(entity);
        var failure = await Assert.ThrowsAsync<DbUpdateException>(() => database.SaveChangesAsync());
        Assert.Equal(sqlState, Assert.IsType<PostgresException>(failure.InnerException).SqlState);
        database.Entry(entity).State = EntityState.Detached;
    }

    private static async Task RejectSqlAsync(DealDropDbContext database, string sqlState, FormattableString sql)
    {
        var failure = await Assert.ThrowsAsync<PostgresException>(() => database.Database.ExecuteSqlInterpolatedAsync(sql));
        Assert.Equal(sqlState, failure.SqlState);
    }

    private static async Task RejectPermissionAsync(DealDropDbContext database, FormattableString sql)
    {
        await using var transaction = await database.Database.BeginTransactionAsync();
        await RejectSqlAsync(database, PostgresErrorCodes.InsufficientPrivilege, sql);
    }
}
