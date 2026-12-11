using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DealDrop.Application.Accounts;
using DealDrop.Application.Deals;
using DealDrop.Application.Payments;
using DealDrop.Application.Reservations;
using DealDrop.Domain.Common;
using DealDrop.Domain.Deals;
using DealDrop.Domain.Inventory;
using DealDrop.Domain.Reservations;
using DealDrop.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DealDrop.IntegrationTests;

[Collection(AuthApiCollection.Name)]
public sealed partial class ReservationApiTests(PostgreSqlFixture postgres) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private const string Reservations = "/api/v1/reservations";
    private const string Staff = "/api/v1/staff/reservations";
    private readonly PostgreSqlFixture _postgres = postgres;
    private readonly AuthApiFactory _api = new(postgres, services => services
        .AddSingleton(_ => new PaymentProviderProbe())
        .AddSingleton<IPaymentProvider>(provider => provider.GetRequiredService<PaymentProviderProbe>()));
    private readonly string _password = "Reservation test passphrase " + Guid.NewGuid().ToString("N");

    public async Task InitializeAsync()
    {
        await _postgres.ResetAccountsAsync();
        await using var scope = _api.Services.CreateAsyncScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        foreach (var role in new[] { BusinessRoles.Admin, BusinessRoles.DealManager, BusinessRoles.Customer })
        {
            Assert.True((await roles.CreateAsync(new IdentityRole<Guid>(role) { Id = Guid.NewGuid() })).Succeeded);
        }
    }

    public Task DisposeAsync() => _api.DisposeAsync().AsTask();

    [Fact]
    public async Task CustomerCanReserveReadCancelAndReplayOriginalReceipt()
    {
        var owner = await AccountAsync("owner", BusinessRoles.DealManager);
        var otherManager = await AccountAsync("other-manager", BusinessRoles.DealManager);
        var admin = await AccountAsync("admin", BusinessRoles.Admin);
        var customer = await AccountAsync("customer", BusinessRoles.Customer);
        var outsider = await AccountAsync("outsider", BusinessRoles.Customer);
        var deal = await DealAsync(owner.Id, 2);
        using var browser = await SignInAsync(customer.Email);
        using var outsiderBrowser = await SignInAsync(outsider.Email);
        using var ownerBrowser = await SignInAsync(owner.Email);
        using var otherBrowser = await SignInAsync(otherManager.Email);
        using var adminBrowser = await SignInAsync(admin.Email);
        using var anonymous = _api.CreateBrowser();

        using var noSession = await anonymous.GetAsync(Reservations + "/me");
        await ProblemAsync(noSession, 401, "UNAUTHENTICATED");
        using var noCsrf = await browser.SendAsync(HttpMethod.Post, ReservePath(deal), new { quantity = 2 },
            useCsrf: false, idempotencyKey: "key-1");
        await ProblemAsync(noCsrf, 400, "CSRF_VALIDATION_FAILED");
        using var staffWrite = await ReserveAsync(ownerBrowser, deal, 1, "key-1");
        await ProblemAsync(staffWrite, 403, "FORBIDDEN");

        using var created = await ReserveAsync(browser, deal, 2, "key-1");
        var receipt = await BodyAsync<HoldReceipt>(created, 201);
        Assert.EndsWith($"/{receipt.Id}", created.Headers.Location?.ToString());
        Assert.Equal("Held", receipt.Status);
        Assert.Equal(15m, receipt.UnitPrice);
        Assert.Equal("USD", receipt.Currency);
        var path = $"{Reservations}/{receipt.Id}";
        using var detail = await browser.GetAsync(path);
        var reservation = await BodyAsync<ReservationDto>(detail, 200);
        Assert.Equal(customer.Id, reservation.CustomerId);
        Assert.Equal("Test deal", reservation.DealTitle);
        Assert.DoesNotContain("\"customerName\"", await detail.Content.ReadAsStringAsync());
        Assert.Equal(TimeSpan.FromMinutes(5), reservation.ExpiresAt - reservation.CreatedAt);
        await AssertInventoryAsync(deal, 2, 0, 2, 0);
        using var customerList = await browser.GetAsync(Reservations + "/me?pageSize=1");
        Assert.Equal(receipt.Id, Assert.Single((await BodyAsync<ReservationPage<ReservationDto>>(customerList, 200)).Items).Id);
        using var ownerList = await ownerBrowser.GetAsync(Staff);
        var staffReservation = Assert.Single((await BodyAsync<ReservationPage<ReservationDto>>(ownerList, 200)).Items);
        Assert.Equal(receipt.Id, staffReservation.Id);
        Assert.Equal("customer", staffReservation.CustomerName);
        Assert.Equal(reservation.DealTitle, staffReservation.DealTitle);
        using var adminDetail = await adminBrowser.GetAsync($"{Staff}/{receipt.Id}");
        Assert.Equal(receipt.Id, (await BodyAsync<ReservationDto>(adminDetail, 200)).Id);
        using var foreignManager = await otherBrowser.GetAsync($"{Staff}/{receipt.Id}");
        await ProblemAsync(foreignManager, 404, "RESOURCE_NOT_FOUND");
        using var staffCancel = await ownerBrowser.SendAsync(HttpMethod.Post, path + "/cancel");
        await ProblemAsync(staffCancel, 403, "FORBIDDEN");
        using var customerStaff = await browser.GetAsync(Staff);
        await ProblemAsync(customerStaff, 403, "FORBIDDEN");
        using var foreignRead = await outsiderBrowser.GetAsync(path);
        await ProblemAsync(foreignRead, 404, "RESOURCE_NOT_FOUND");
        using var foreignHistory = await outsiderBrowser.GetAsync(path + "/history");
        await ProblemAsync(foreignHistory, 404, "RESOURCE_NOT_FOUND");
        using var foreignCancel = await outsiderBrowser.SendAsync(HttpMethod.Post, path + "/cancel");
        await ProblemAsync(foreignCancel, 404, "RESOURCE_NOT_FOUND");
        using var noCancelCsrf = await browser.SendAsync(HttpMethod.Post, path + "/cancel", useCsrf: false);
        await ProblemAsync(noCancelCsrf, 400, "CSRF_VALIDATION_FAILED");

        using var cancelled = await browser.SendAsync(HttpMethod.Post, path + "/cancel");
        Assert.Equal("Cancelled", (await BodyAsync<ReservationDto>(cancelled, 200)).Status);
        using var repeated = await browser.SendAsync(HttpMethod.Post, path + "/cancel");
        await ProblemAsync(repeated, 409, "INVALID_STATE_TRANSITION");
        using var replay = await ReserveAsync(browser, deal, 2, "key-1");
        Assert.Equal(receipt, await BodyAsync<HoldReceipt>(replay, 201));
        Assert.Equal(created.Headers.Location, replay.Headers.Location);
        using var historyResponse = await browser.GetAsync(path + "/history");
        var history = await BodyAsync<ReservationPage<ReservationHistoryDto>>(historyResponse, 200);
        Assert.Equal(new[] { "Held", "Cancelled" }, history.Items.Select(item => item.NewStatus));
        Assert.Null(history.Items[0].PreviousStatus);
        Assert.All(history.Items, item => Assert.Equal(customer.Id, item.ActorUserId));
        await AssertInventoryAsync(deal, 2, 2, 0, 0);
        await using var db = _postgres.CreateRuntimeContext();
        Assert.Equal(DealStatus.Live, (await db.Deals.SingleAsync()).Status);
    }

    [Fact]
    public async Task ValidationAndStockRejectionsDoNotConsumeTheKey()
    {
        var owner = await AccountAsync("owner", BusinessRoles.DealManager);
        var customer = await AccountAsync("customer", BusinessRoles.Customer);
        var live = await DealAsync(owner.Id, 2);
        var future = await DealAsync(owner.Id, 2, startMinutes: 5, endMinutes: 20);
        var ended = await DealAsync(owner.Id, 2, startMinutes: -20, endMinutes: -5);
        var draft = await DealAsync(owner.Id, 2, draft: true);
        using var browser = await SignInAsync(customer.Email);
        using var invalid = await ReserveAsync(browser, live, 0, "invalid");
        await ProblemAsync(invalid, 400, "VALIDATION_FAILED");
        using var noKey = await ReserveAsync(browser, live, 1, null);
        await ProblemAsync(noKey, 400, "VALIDATION_FAILED");
        using var longKey = await ReserveAsync(browser, live, 1, new string('x', 129));
        await ProblemAsync(longKey, 400, "VALIDATION_FAILED");
        using var forged = await browser.SendAsync(HttpMethod.Post, ReservePath(live),
            new { quantity = 1, customerId = owner.Id }, idempotencyKey: "forged");
        await ProblemAsync(forged, 400, "VALIDATION_FAILED");
        using var upcoming = await ReserveAsync(browser, future, 1, "future");
        await ProblemAsync(upcoming, 409, "DEAL_NOT_LIVE");
        using var expired = await ReserveAsync(browser, ended, 1, "ended");
        await ProblemAsync(expired, 409, "DEAL_NOT_LIVE");
        using var hidden = await ReserveAsync(browser, draft, 1, "draft");
        await ProblemAsync(hidden, 404, "RESOURCE_NOT_FOUND");
        using var insufficient = await ReserveAsync(browser, live, 3, "retry");
        await ProblemAsync(insufficient, 409, "INSUFFICIENT_STOCK");
        using var created = await ReserveAsync(browser, live, 1, "retry");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        await using var db = _postgres.CreateRuntimeContext();
        Assert.Equal(1, await db.IdempotencyRecords.CountAsync());
    }

    [Fact]
    public async Task ConcurrentDuplicatesReplayAndDifferentKeysRespectCustomerLimit()
    {
        var owner = await AccountAsync("owner", BusinessRoles.DealManager);
        var customer = await AccountAsync("customer", BusinessRoles.Customer);
        var other = await AccountAsync("other", BusinessRoles.Customer);
        var deal = await DealAsync(owner.Id, 10);
        var otherDeal = await DealAsync(owner.Id, 10);
        using var browser = await SignInAsync(customer.Email);
        using var otherBrowser = await SignInAsync(other.Email);
        var duplicates = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => ReserveAsync(browser, deal, 1, "same")));
        var ids = new HashSet<Guid>();
        foreach (var response in duplicates)
        {
            using (response)
            {
                ids.Add((await BodyAsync<HoldReceipt>(response, 201)).Id);
            }
        }
        Assert.Single(ids);

        using var quantityConflict = await ReserveAsync(browser, deal, 2, "same");
        await ProblemAsync(quantityConflict, 409, "IDEMPOTENCY_CONFLICT");
        using var dealConflict = await ReserveAsync(browser, otherDeal, 1, "same");
        await ProblemAsync(dealConflict, 409, "IDEMPOTENCY_CONFLICT");
        var competing = await Task.WhenAll(ReserveAsync(browser, deal, 1, "new-a"), ReserveAsync(browser, deal, 1, "new-b"));
        using var one = competing[0];
        using var two = competing[1];
        Assert.Single(competing, response => response.StatusCode == HttpStatusCode.Created);
        await ProblemAsync(Assert.Single(competing, response => response.StatusCode == HttpStatusCode.Conflict),
            409, "CUSTOMER_LIMIT_EXCEEDED");

        using var independent = await ReserveAsync(otherBrowser, deal, 1, "same");
        Assert.Equal(HttpStatusCode.Created, independent.StatusCode);
        await AssertInventoryAsync(deal, 10, 7, 3, 0);
        await using var db = _postgres.CreateRuntimeContext();
        Assert.Equal(3, await db.IdempotencyRecords.CountAsync());
        Assert.Equal(2, await db.Reservations.CountAsync(item => item.CustomerId == customer.Id));
    }

    [Fact]
    public async Task TenCompetingCustomersCanHoldOnlyThreeAvailableUnits()
    {
        var owner = await AccountAsync("owner", BusinessRoles.DealManager);
        var deal = await DealAsync(owner.Id, 3);
        var browsers = new List<TestBrowser>();
        try
        {
            for (var index = 0; index < 10; index++)
            {
                var customer = await AccountAsync($"competitor-{index}", BusinessRoles.Customer);
                browsers.Add(await SignInAsync(customer.Email));
            }

            var results = await Task.WhenAll(browsers.Select(browser => ReserveAsync(browser, deal, 1, "same-user-scoped-key")));
            var accepted = 0;
            var rejected = 0;
            foreach (var response in results)
            {
                using (response)
                {
                    if (response.StatusCode == HttpStatusCode.Created)
                    {
                        accepted += (await BodyAsync<HoldReceipt>(response, 201)).Quantity;
                    }
                    else
                    {
                        await ProblemAsync(response, 409, "INSUFFICIENT_STOCK");
                        rejected++;
                    }
                }
            }
            Assert.Equal(3, accepted);
            Assert.Equal(7, rejected);
            await AssertInventoryAsync(deal, 3, 0, 3, 0);
            await using var db = _postgres.CreateRuntimeContext();
            Assert.Equal(3, await db.Reservations.SumAsync(item => item.Quantity));
            Assert.Equal(3, await db.IdempotencyRecords.CountAsync());
            Assert.Equal(3, await db.ReservationStatusHistories.CountAsync());
            Assert.Equal(DealStatus.SoldOut, (await db.Deals.SingleAsync()).Status);
        }
        finally
        {
            foreach (var browser in browsers) browser.Dispose();
        }
    }

    [Fact]
    public async Task ConcurrentWorkersAndCancellationReleaseExpiredStockOnceAndProtectPendingPayment()
    {
        var owner = await AccountAsync("owner", BusinessRoles.DealManager);
        var customer = await AccountAsync("customer", BusinessRoles.Customer);
        var other = await AccountAsync("other", BusinessRoles.Customer);
        var deal = await DealAsync(owner.Id, 2, customerLimit: 1);
        using var browser = await SignInAsync(customer.Email);
        using var otherBrowser = await SignInAsync(other.Email);
        using var heldResponse = await ReserveAsync(browser, deal, 1, "held");
        var held = await BodyAsync<HoldReceipt>(heldResponse, 201);
        using var pendingResponse = await ReserveAsync(otherBrowser, deal, 1, "pending");
        var pending = await BodyAsync<HoldReceipt>(pendingResponse, 201);
        await using var db = _postgres.CreateRuntimeContext();
        await db.Database.ExecuteSqlAsync($"UPDATE public.reservations SET expires_at = clock_timestamp() WHERE id = {held.Id}");
        await db.Database.ExecuteSqlAsync($"UPDATE public.reservations SET expires_at = clock_timestamp(), status = 'PaymentPending' WHERE id = {pending.Id}");
        var path = $"{Reservations}/{held.Id}";
        var cancel = browser.SendAsync(HttpMethod.Post, path + "/cancel");
        var jobs = await Task.WhenAll(ExpireAsync(1), ExpireAsync(1));
        using var expiredCancel = await cancel;
        await ProblemAsync(expiredCancel, 409, "HOLD_EXPIRED");
        // Both workers may skip the deal while cancellation holds its lock. The next poll must pick it up.
        Assert.Equal(1, jobs.Sum() + await ExpireAsync(100));
        Assert.Equal(0, await ExpireAsync(100));
        using var protectedCancel = await otherBrowser.SendAsync(HttpMethod.Post, $"{Reservations}/{pending.Id}/cancel");
        await ProblemAsync(protectedCancel, 409, "INVALID_STATE_TRANSITION");
        using var activeHistory = await browser.GetAsync(path + "/history");
        var history = await BodyAsync<ReservationPage<ReservationHistoryDto>>(activeHistory, 200);
        Assert.Equal("System", history.Items[1].ActorType);
        Assert.Equal("Expired", history.Items[1].NewStatus);
        Assert.Equal(DealStatus.Live, (await db.Deals.SingleAsync()).Status);
        await AssertInventoryAsync(deal, 2, 1, 1, 0);
    }

    [Fact]
    public async Task TwoWorkersExpireTheSameCandidateAtMostOnce()
    {
        var owner = await AccountAsync("owner", BusinessRoles.DealManager);
        var customer = await AccountAsync("customer", BusinessRoles.Customer);
        var deal = await DealAsync(owner.Id, 1);
        using var browser = await SignInAsync(customer.Email);
        using var result = await ReserveAsync(browser, deal, 1, "duplicate-expiry");
        var held = await BodyAsync<HoldReceipt>(result, 201);
        await using var db = _postgres.CreateRuntimeContext();
        await db.Database.ExecuteSqlAsync($"UPDATE public.reservations SET expires_at = clock_timestamp() WHERE id = {held.Id}");

        Assert.Equal(1, (await Task.WhenAll(ExpireAsync(1), ExpireAsync(1))).Sum());
        Assert.Equal(0, await ExpireAsync(1));
        Assert.Equal(1, await db.StockLedgerEntries.CountAsync(entry => entry.MovementType == StockMovementType.Expire));
        Assert.Equal(1, await db.ReservationStatusHistories.CountAsync(entry => entry.NewStatus == ReservationStatus.Expired));
        await AssertInventoryAsync(deal, 1, 1, 0, 0);
    }

    [Fact]
    public async Task UnreleasedExpiredHoldsAndPendingOrConfirmedQuantitiesCountTowardLimit()
    {
        var owner = await AccountAsync("owner", BusinessRoles.DealManager);
        var customer = await AccountAsync("customer", BusinessRoles.Customer);
        var deal = await DealAsync(owner.Id, 5, customerLimit: 1);
        using var browser = await SignInAsync(customer.Email);
        using var result = await ReserveAsync(browser, deal, 1, "held");
        var reservation = await BodyAsync<HoldReceipt>(result, 201);
        await using var db = _postgres.CreateRuntimeContext();
        await db.Database.ExecuteSqlAsync($"UPDATE public.reservations SET expires_at = clock_timestamp() WHERE id = {reservation.Id}");
        using var expiredButUnreleased = await ReserveAsync(browser, deal, 1, "limit");
        await ProblemAsync(expiredButUnreleased, 409, "CUSTOMER_LIMIT_EXCEEDED");
        await db.Database.ExecuteSqlAsync($"UPDATE public.reservations SET status = 'PaymentPending' WHERE id = {reservation.Id}");
        using var pending = await ReserveAsync(browser, deal, 1, "limit");
        await ProblemAsync(pending, 409, "CUSTOMER_LIMIT_EXCEEDED");
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await db.Deals.FromSql($"SELECT * FROM public.deals WHERE id = {deal} FOR UPDATE").SingleAsync();
            var entry = await db.Reservations.SingleAsync(item => item.Id == reservation.Id);
            var inventory = await db.DealInventories.SingleAsync(item => item.DealId == deal);
            var now = await NowAsync();
            entry.ConfirmPayment(now);
            var change = inventory.Confirm(entry.Quantity, now);
            db.StockLedgerEntries.Add(StockLedgerEntry.Create(Guid.NewGuid(), deal, entry.Id, null, ActorType.System,
                StockMovementType.Confirm, change, "Test fixture confirmation", now));
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        using var confirmed = await ReserveAsync(browser, deal, 1, "limit");
        await ProblemAsync(confirmed, 409, "CUSTOMER_LIMIT_EXCEEDED");
        using var confirmedCancel = await browser.SendAsync(HttpMethod.Post, $"{Reservations}/{reservation.Id}/cancel");
        await ProblemAsync(confirmedCancel, 409, "INVALID_STATE_TRANSITION");
        Assert.Equal(0, await ExpireAsync(100));
        await AssertInventoryAsync(deal, 5, 4, 0, 1);
    }

    [Fact]
    public async Task ExpirationDoesNotReopenDealAfterItsEnd()
    {
        var owner = await AccountAsync("owner", BusinessRoles.DealManager);
        var customer = await AccountAsync("customer", BusinessRoles.Customer);
        var deal = await DealAsync(owner.Id, 1);
        using var browser = await SignInAsync(customer.Email);
        using var result = await ReserveAsync(browser, deal, 1, "past-end");
        var held = await BodyAsync<HoldReceipt>(result, 201);
        await using var db = _postgres.CreateRuntimeContext();
        await db.Database.ExecuteSqlAsync($"UPDATE public.reservations SET expires_at = clock_timestamp() WHERE id = {held.Id}");
        await db.Database.ExecuteSqlAsync($"UPDATE public.deals SET end_at = clock_timestamp() WHERE id = {deal}");
        Assert.Equal(1, await ExpireAsync(100));
        Assert.Equal(DealStatus.Ended, (await db.Deals.SingleAsync()).Status);
        await AssertInventoryAsync(deal, 1, 1, 0, 0);
    }

    [Fact]
    public async Task ReserveRacingStockAdjustmentAndLifecycleKeepsOneConsistentWinner()
    {
        var admin = await AccountAsync("admin", BusinessRoles.Admin);
        var customer = await AccountAsync("customer", BusinessRoles.Customer);
        var deal = await DealAsync(admin.Id, 1);
        using var adminBrowser = await SignInAsync(admin.Email);
        using var browser = await SignInAsync(customer.Email);
        await using var scope = _api.Services.CreateAsyncScope();
        var processor = scope.ServiceProvider.GetRequiredService<IDealLifecycleProcessor>();
        var lifecycle = processor.ProcessDueAsync(100, CancellationToken.None);
        var reserve = ReserveAsync(browser, deal, 1, "race");
        var adjust = adminBrowser.SendAsync(HttpMethod.Post, $"/api/v1/staff/deals/{deal}/stock-adjustments",
            new StockAdjustmentInput(-1, "Stock count"));
        using var reserveResult = await reserve;
        using var adjustResult = await adjust;
        await lifecycle;
        if (reserveResult.StatusCode == HttpStatusCode.Created)
        {
            await ProblemAsync(adjustResult, 409, "INSUFFICIENT_STOCK");
            await AssertInventoryAsync(deal, 1, 0, 1, 0);
        }
        else
        {
            await ProblemAsync(reserveResult, 409, "INSUFFICIENT_STOCK");
            Assert.Equal(HttpStatusCode.OK, adjustResult.StatusCode);
            await AssertInventoryAsync(deal, 0, 0, 0, 0);
        }
    }

    [Fact]
    public async Task ReserveRechecksTheDeadlineAfterWaitingForTheDealLock()
    {
        var owner = await AccountAsync("owner", BusinessRoles.DealManager);
        var customer = await AccountAsync("customer", BusinessRoles.Customer);
        var deal = await DealAsync(owner.Id, 1);
        using var browser = await SignInAsync(customer.Email);
        await using var holder = _postgres.CreateRuntimeContext();
        await using var observer = _postgres.CreateRuntimeContext();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var transaction = await holder.Database.BeginTransactionAsync(deadline.Token);
        await holder.Deals.FromSql($"SELECT * FROM public.deals WHERE id = {deal} FOR UPDATE").SingleAsync(deadline.Token);
        var pending = ReserveAsync(browser, deal, 1, "waiting-for-deadline");

        while (!await observer.Database.SqlQuery<bool>($"""
            SELECT EXISTS (
                SELECT 1 FROM pg_stat_activity
                WHERE pid <> pg_backend_pid() AND wait_event_type = 'Lock'
                  AND query LIKE '%public.deals%' AND query LIKE '%FOR UPDATE%'
            ) AS "Value"
            """).SingleAsync(deadline.Token))
        {
            Assert.False(pending.IsCompleted, "The reserve request completed before the deal lock was released.");
        }

        await holder.Database.ExecuteSqlAsync($"UPDATE public.deals SET end_at = clock_timestamp() WHERE id = {deal}",
            deadline.Token);
        await transaction.CommitAsync(deadline.Token);
        using var result = await pending;
        await ProblemAsync(result, 409, "DEAL_NOT_LIVE");
        Assert.Equal(0, await observer.IdempotencyRecords.CountAsync());
        await AssertInventoryAsync(deal, 1, 1, 0, 0);
    }

    [Fact]
    public async Task LedgerFailureRollsBackTheHoldStockHistoryAndKey()
    {
        var owner = await AccountAsync("owner", BusinessRoles.DealManager);
        var customer = await AccountAsync("customer", BusinessRoles.Customer);
        var deal = await DealAsync(owner.Id, 1);
        using var browser = await SignInAsync(customer.Email);
        await using var migration = _postgres.CreateMigrationContext();
        await migration.Database.ExecuteSqlRawAsync("""
            ALTER TABLE public.stock_ledger ADD CONSTRAINT ck_reserve_test_rollback
            CHECK (movement_type <> 'Reserve') NOT VALID
            """);
        try
        {
            using var rejected = await ReserveAsync(browser, deal, 1, "rolled-back");
            Assert.Equal(HttpStatusCode.InternalServerError, rejected.StatusCode);
            Assert.DoesNotContain("ck_reserve_test_rollback", await rejected.Content.ReadAsStringAsync());
            await AssertInventoryAsync(deal, 1, 1, 0, 0);
            await using var db = _postgres.CreateRuntimeContext();
            Assert.Equal(0, await db.Reservations.CountAsync());
            Assert.Equal(0, await db.ReservationStatusHistories.CountAsync());
            Assert.Equal(0, await db.IdempotencyRecords.CountAsync());
            Assert.Equal(DealStatus.Scheduled, (await db.Deals.SingleAsync()).Status);
        }
        finally
        {
            await migration.Database.ExecuteSqlRawAsync(
                "ALTER TABLE public.stock_ledger DROP CONSTRAINT ck_reserve_test_rollback");
        }

        using var retried = await ReserveAsync(browser, deal, 1, "rolled-back");
        Assert.Equal(HttpStatusCode.Created, retried.StatusCode);
    }

    private async Task<(Guid Id, string Email)> AccountAsync(string name, string role)
    {
        await using var scope = _api.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<DealDropUser>>();
        var email = name + "@example.test";
        var now = await NowAsync();
        var account = new DealDropUser
        {
            Id = Guid.NewGuid(), Email = email, UserName = email, FullName = name,
            IsActive = true, CreatedAt = now, UpdatedAt = now
        };
        Assert.True((await users.CreateAsync(account, _password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(account, role)).Succeeded);
        return (account.Id, email);
    }

    private async Task<TestBrowser> SignInAsync(string email)
    {
        var browser = _api.CreateBrowser();
        using var response = await browser.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new { email, password = _password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await browser.GetCsrfAsync();
        return browser;
    }

    private async Task<Guid> DealAsync(Guid owner, int stock, int customerLimit = 2, int startMinutes = -5,
        int endMinutes = 30, bool draft = false, int holdDurationSeconds = 300)
    {
        var now = await NowAsync();
        var start = now.AddMinutes(startMinutes);
        var createdAt = start.AddMinutes(-1);
        var deal = Deal.Create(Guid.NewGuid(), owner, "Test deal", "Reservation fixture",
            "https://example.test/item.png", 20m, 15m, "USD", start, now.AddMinutes(endMinutes), customerLimit,
            holdDurationSeconds, createdAt);
        if (!draft)
        {
            deal.Schedule(createdAt);
        }
        var (inventory, delta) = DealInventory.Initialize(deal.Id, stock, createdAt);
        await using var db = _postgres.CreateRuntimeContext();
        db.AddRange(deal, inventory, StockLedgerEntry.Create(Guid.NewGuid(), deal.Id, null, null, ActorType.System,
            StockMovementType.InitialStock, delta, "Initial fixture stock", createdAt));
        await db.SaveChangesAsync();
        return deal.Id;
    }

    private async Task<DateTimeOffset> NowAsync()
    {
        await using var db = _postgres.CreateRuntimeContext();
        return await db.Database.SqlQuery<DateTimeOffset>($"SELECT clock_timestamp() AS \"Value\"").SingleAsync();
    }

    private async Task<int> ExpireAsync(int size)
    {
        await using var scope = _api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IReservationExpiration>().ExpireDueAsync(size, CancellationToken.None);
    }

    private async Task AssertInventoryAsync(Guid dealId, int total, int available, int held, int sold)
    {
        await using var db = _postgres.CreateRuntimeContext();
        var inventory = await db.DealInventories.SingleAsync(item => item.DealId == dealId);
        Assert.Equal((total, available, held, sold),
            (inventory.TotalStock, inventory.AvailableStock, inventory.HeldStock, inventory.SoldStock));
        var ledger = await db.StockLedgerEntries.Where(item => item.DealId == dealId).ToListAsync();
        Assert.Equal((total, available, held, sold),
            (ledger.Sum(item => item.TotalDelta), ledger.Sum(item => item.AvailableDelta),
                ledger.Sum(item => item.HeldDelta), ledger.Sum(item => item.SoldDelta)));
    }

    private static string ReservePath(Guid deal) => $"/api/v1/deals/{deal}/reservations";

    private static Task<HttpResponseMessage> ReserveAsync(TestBrowser browser, Guid deal, int quantity, string? key) =>
        browser.SendAsync(HttpMethod.Post, ReservePath(deal), new { quantity }, idempotencyKey: key);

    private static async Task<T> BodyAsync<T>(HttpResponseMessage response, int status)
    {
        Assert.Equal(status, (int)response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task ProblemAsync(HttpResponseMessage response, int status, string code)
    {
        var body = await BodyAsync<JsonElement>(response, status);
        Assert.Equal(code, body.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("traceId").GetString()));
    }
}
