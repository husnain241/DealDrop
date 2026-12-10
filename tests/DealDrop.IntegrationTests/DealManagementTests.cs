using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DealDrop.Application.Accounts;
using DealDrop.Application.Deals;
using DealDrop.Domain.Common;
using DealDrop.Domain.Deals;
using DealDrop.Domain.Inventory;
using DealDrop.Domain.Reservations;
using DealDrop.Infrastructure.Accounts;
using DealDrop.Infrastructure.Deals;
using DealDrop.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DealDrop.IntegrationTests;

[Collection(AuthApiCollection.Name)]
public sealed class DealManagementTests(PostgreSqlFixture postgres) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private const string Staff = "/api/v1/staff/deals";
    private const string Public = "/api/v1/deals";
    private readonly AuthApiFactory _api = new(postgres);
    private readonly string _password = "Deal test passphrase " + Guid.NewGuid().ToString("N");

    public async Task InitializeAsync()
    {
        await postgres.ResetAccountsAsync();
        await using var scope = _api.Services.CreateAsyncScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        foreach (var role in new[] { BusinessRoles.Admin, BusinessRoles.DealManager, BusinessRoles.Customer })
        {
            Assert.True((await roles.CreateAsync(new IdentityRole<Guid>(role) { Id = Guid.NewGuid() })).Succeeded);
        }
    }

    public Task DisposeAsync() => _api.DisposeAsync().AsTask();

    [Fact]
    public async Task CreateInitializesZeroStockAndLedgerAndHidesDrafts()
    {
        var owner = await CreateAccountAsync("owner@example.test", BusinessRoles.DealManager);
        using var manager = await SignInAsync("owner@example.test");
        using var visitor = _api.CreateBrowser();
        var input = MakeInput(await NowAsync(), stock: 0);
        using var noCsrf = await manager.SendAsync(HttpMethod.Post, Staff, input, useCsrf: false);
        await AssertProblemAsync(noCsrf, HttpStatusCode.BadRequest, "CSRF_VALIDATION_FAILED");

        var created = await CreateAsync(manager, input);
        Assert.Equal(owner, created.CreatedByUserId);
        Assert.Equal("Draft", created.Deal.Status);
        Assert.Equal(0, created.Inventory.TotalStock);
        Assert.Equal(TimeSpan.Zero, created.CreatedAt.Offset);
        var id = created.Deal.Id;

        var ledger = await ReadAsync<LedgerPageDto>(await manager.GetAsync($"{Staff}/{id}/ledger?pageSize=1"));
        var entry = Assert.Single(ledger.Items);
        Assert.Equal("InitialStock", entry.MovementType);
        Assert.Equal(owner, entry.ActorUserId);
        Assert.Equal("Deal reviewer", entry.ActorName);
        Assert.Equal(BusinessRoles.DealManager, entry.ActorRole);
        Assert.Equal(0, entry.TotalDelta);
        Assert.Equal(created.Deal.Title, ledger.DealTitle);
        Assert.Equal(created.Inventory, ledger.Inventory);
        Assert.Equal(created.Inventory, await ReadAsync<InventoryDto>(await manager.GetAsync($"{Staff}/{id}/inventory")));

        using var hidden = await visitor.GetAsync($"{Public}/{id}");
        await AssertProblemAsync(hidden, HttpStatusCode.NotFound, "RESOURCE_NOT_FOUND");
        Assert.Empty((await ReadAsync<DealPage<DealDto>>(await visitor.GetAsync(Public))).Items);
        Assert.Single((await ReadAsync<DealPage<StaffDealDto>>(await manager.GetAsync(Staff))).Items);
    }

    [Fact]
    public async Task InvalidInputAndMassAssignmentLeaveNoInventoryOrLedger()
    {
        await CreateAccountAsync("admin@example.test", BusinessRoles.Admin);
        using var admin = await SignInAsync("admin@example.test");
        var input = MakeInput(await NowAsync());
        foreach (var invalid in new[]
        {
            input with { DealPrice = input.OriginalPrice }, input with { TotalStock = -1 },
            input with { ImageUrl = "javascript:alert(1)" }, input with { Title = new string('x', 201) },
            input with { EndAt = input.GoLiveAt.AddTicks(1) }
        })
        {
            using var response = await admin.SendAsync(HttpMethod.Post, Staff, invalid);
            await AssertProblemAsync(response, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        }

        var injected = JsonSerializer.SerializeToNode(input, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.AsObject();
        injected["createdByUserId"] = Guid.NewGuid();
        injected["status"] = "Live";
        injected["heldStock"] = 100;
        using var massAssignment = await admin.SendAsync(HttpMethod.Post, Staff, injected);
        await AssertProblemAsync(massAssignment, HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        await using var database = postgres.CreateRuntimeContext();
        Assert.False(await database.Deals.AnyAsync());
        Assert.False(await database.DealInventories.AnyAsync());
        Assert.False(await database.StockLedgerEntries.AnyAsync());
    }

    [Fact]
    public async Task StaffOwnershipAdministrationAndLifecyclePermissionsAreEnforced()
    {
        await CreateAccountAsync("owner@example.test", BusinessRoles.DealManager);
        await CreateAccountAsync("other@example.test", BusinessRoles.DealManager);
        await CreateAccountAsync("admin@example.test", BusinessRoles.Admin);
        await CreateAccountAsync("customer@example.test", BusinessRoles.Customer);
        using var owner = await SignInAsync("owner@example.test");
        using var other = await SignInAsync("other@example.test");
        using var admin = await SignInAsync("admin@example.test");
        using var customer = await SignInAsync("customer@example.test");
        using var anonymous = _api.CreateBrowser();
        var now = await NowAsync();
        var input = MakeInput(now);

        var id = (await CreateAsync(owner, input)).Deal.Id;
        var adminDeal = await CreateAsync(admin, input with { Title = "Admin deal" });
        using var unauthenticated = await anonymous.GetAsync(Staff);
        await AssertProblemAsync(unauthenticated, HttpStatusCode.Unauthorized, "UNAUTHENTICATED");
        using var forbidden = await customer.SendAsync(HttpMethod.Post, Staff, input);
        await AssertProblemAsync(forbidden, HttpStatusCode.Forbidden, "FORBIDDEN");

        foreach (var ending in new[] { "", "/inventory", "/ledger" })
        {
            using var inaccessible = await other.GetAsync($"{Staff}/{id}{ending}");
            await AssertProblemAsync(inaccessible, HttpStatusCode.NotFound, "RESOURCE_NOT_FOUND");
        }

        var editInput = new DealInput("Changed", input.Description, input.ImageUrl, input.OriginalPrice, input.DealPrice,
            input.Currency, input.GoLiveAt, input.EndAt, input.CustomerLimit, input.HoldDurationSeconds);
        using var foreignEdit = await other.SendAsync(HttpMethod.Put, $"{Staff}/{id}", editInput);
        await AssertProblemAsync(foreignEdit, HttpStatusCode.NotFound, "RESOURCE_NOT_FOUND");
        using var foreignSchedule = await other.SendAsync(HttpMethod.Post, $"{Staff}/{id}/schedule");
        await AssertProblemAsync(foreignSchedule, HttpStatusCode.NotFound, "RESOURCE_NOT_FOUND");
        using var managerAdjustment = await owner.SendAsync(HttpMethod.Post, $"{Staff}/{id}/stock-adjustments",
            new StockAdjustmentInput(1, "Manager adjustment"));
        await AssertProblemAsync(managerAdjustment, HttpStatusCode.Forbidden, "FORBIDDEN");

        var edited = await ReadAsync<StaffDealDto>(await admin.SendAsync(HttpMethod.Put, $"{Staff}/{id}", editInput));
        Assert.Equal("Changed", edited.Deal.Title);
        Assert.Equal(input.TotalStock, edited.Inventory.TotalStock);
        var scheduled = await ReadAsync<StaffDealDto>(await owner.SendAsync(HttpMethod.Post, $"{Staff}/{id}/schedule"));
        Assert.Equal("Scheduled", scheduled.Deal.Status);
        var publicDeal = await ReadAsync<DealDto>(await anonymous.GetAsync($"{Public}/{id}"));
        Assert.Equal("Scheduled", publicDeal.Status);
        using var editScheduled = await admin.SendAsync(HttpMethod.Put, $"{Staff}/{id}", editInput);
        await AssertProblemAsync(editScheduled, HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION");
        using var reschedule = await owner.SendAsync(HttpMethod.Post, $"{Staff}/{id}/schedule");
        await AssertProblemAsync(reschedule, HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION");

        var past = await CreateAsync(admin, input with { GoLiveAt = now.AddMinutes(-1) });
        using var staleDraft = await admin.SendAsync(HttpMethod.Post, $"{Staff}/{past.Deal.Id}/schedule");
        await AssertProblemAsync(staleDraft, HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION");
        Assert.Empty((await ReadAsync<DealPage<StaffDealDto>>(await other.GetAsync(Staff))).Items);
        Assert.Equal(id, Assert.Single((await ReadAsync<DealPage<StaffDealDto>>(await owner.GetAsync(Staff))).Items).Deal.Id);
        var adminPage = await ReadAsync<DealPage<StaffDealDto>>(await admin.GetAsync(Staff + "?pageSize=1"));
        Assert.Equal(3, adminPage.TotalCount);
        Assert.Single(adminPage.Items);
        Assert.Equal("Draft", (await ReadAsync<StaffDealDto>(await admin.GetAsync($"{Staff}/{adminDeal.Deal.Id}"))).Deal.Status);
    }

    [Fact]
    public async Task ReadsRespectDeadlinesWhileWorkerIsDelayedAndProcessorPersistsDueTransitions()
    {
        var owner = await CreateAccountAsync("owner@example.test", BusinessRoles.DealManager);
        var now = await NowAsync();
        var due = await InsertScheduledAsync(owner, now.AddHours(-1), now.AddHours(1), stock: 5);
        var empty = await InsertScheduledAsync(owner, now.AddHours(-1), now.AddHours(1), stock: 0);
        var expired = await InsertScheduledAsync(owner, now.AddHours(-2), now.AddHours(-1), stock: 5);
        var future = await InsertScheduledAsync(owner, now.AddHours(1), now.AddHours(2), stock: 0);

        using var visitor = _api.CreateBrowser();
        var list = await ReadAsync<DealPage<DealDto>>(await visitor.GetAsync(Public));
        Assert.Equal(new[] { due, future }, list.Items.Select(deal => deal.Id));
        Assert.Equal("Live", list.Items[0].Status);
        Assert.Equal("Scheduled", list.Items[1].Status);
        Assert.Equal("SoldOut", (await ReadAsync<DealDto>(await visitor.GetAsync($"{Public}/{empty}"))).Status);
        using var expiredDetails = await visitor.GetAsync($"{Public}/{expired}");
        await AssertProblemAsync(expiredDetails, HttpStatusCode.NotFound, "RESOURCE_NOT_FOUND");

        using var ownerBrowser = await SignInAsync("owner@example.test");
        Assert.Equal("Ended", (await ReadAsync<StaffDealDto>(await ownerBrowser.GetAsync($"{Staff}/{expired}"))).Deal.Status);
        await using var scope = _api.Services.CreateAsyncScope();
        var lifecycle = scope.ServiceProvider.GetRequiredService<IDealLifecycleProcessor>();
        Assert.Equal(2, await lifecycle.ProcessDueAsync(2, CancellationToken.None));
        Assert.Equal(1, await lifecycle.ProcessDueAsync(2, CancellationToken.None));
        Assert.Equal(0, await lifecycle.ProcessDueAsync(2, CancellationToken.None));

        await using var database = postgres.CreateRuntimeContext();
        var statuses = await database.Deals.ToDictionaryAsync(deal => deal.Id, deal => deal.Status);
        Assert.Equal(DealStatus.Live, statuses[due]);
        Assert.Equal(DealStatus.SoldOut, statuses[empty]);
        Assert.Equal(DealStatus.Ended, statuses[expired]);
        Assert.Equal(DealStatus.Scheduled, statuses[future]);
        Assert.Equal(4, await database.StockLedgerEntries.CountAsync());
    }

    [Fact]
    public async Task ConcurrentAdminAdjustmentsAndLifecycleKeepStockAndLedgerConsistent()
    {
        var adminId = await CreateAccountAsync("admin@example.test", BusinessRoles.Admin);
        using var admin = await SignInAsync("admin@example.test");
        var now = await NowAsync();
        var id = await InsertScheduledAsync(adminId, now.AddHours(-1), now.AddHours(1), stock: 2);
        await using var lifecycleScope = _api.Services.CreateAsyncScope();
        var lifecycle = lifecycleScope.ServiceProvider.GetRequiredService<IDealLifecycleProcessor>();

        var changes = Enumerable.Range(0, 3).Select(_ => admin.SendAsync(HttpMethod.Post,
            $"{Staff}/{id}/stock-adjustments", new StockAdjustmentInput(-1, "Concurrent adjustment"))).ToArray();
        var processor = lifecycle.ProcessDueAsync(100, CancellationToken.None);
        var results = await Task.WhenAll(changes);
        await processor;
        using var first = results[0];
        using var second = results[1];
        using var third = results[2];
        Assert.Equal(2, results.Count(response => response.StatusCode == HttpStatusCode.OK));
        await AssertProblemAsync(Assert.Single(results, result => result.StatusCode == HttpStatusCode.Conflict),
            HttpStatusCode.Conflict, "INSUFFICIENT_STOCK");

        await using var database = postgres.CreateRuntimeContext();
        Assert.Equal(DealStatus.SoldOut, (await database.Deals.AsNoTracking().SingleAsync()).Status);
        var restored = await ReadAsync<StaffDealDto>(await admin.SendAsync(HttpMethod.Post,
            $"{Staff}/{id}/stock-adjustments", new StockAdjustmentInput(4, "Reopen stock")));
        Assert.Equal("Live", restored.Deal.Status);
        Assert.Equal(4, restored.Inventory.TotalStock);
        Assert.Equal(4, restored.Inventory.AvailableStock);
        Assert.Equal(0, restored.Inventory.HeldStock);
        Assert.Equal(0, restored.Inventory.SoldStock);
        Assert.Equal(4, await database.StockLedgerEntries.SumAsync(entry => entry.TotalDelta));
        Assert.Equal(4, await database.StockLedgerEntries.SumAsync(entry => entry.AvailableDelta));
        Assert.Equal(4, await database.StockLedgerEntries.CountAsync());

        using var overflow = await admin.SendAsync(HttpMethod.Post, $"{Staff}/{id}/stock-adjustments",
            new StockAdjustmentInput(int.MaxValue, "Overflow"));
        await AssertProblemAsync(overflow, HttpStatusCode.Conflict, "STOCK_LIMIT_EXCEEDED");
        using var zero = await admin.SendAsync(HttpMethod.Post, $"{Staff}/{id}/stock-adjustments",
            new StockAdjustmentInput(0, "Zero"));
        await AssertProblemAsync(zero, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        using var missingReason = await admin.SendAsync(HttpMethod.Post, $"{Staff}/{id}/stock-adjustments",
            new StockAdjustmentInput(1, " "));
        await AssertProblemAsync(missingReason, HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        var ended = await InsertScheduledAsync(adminId, now.AddHours(-2), now.AddHours(-1), stock: 0);
        using var late = await admin.SendAsync(HttpMethod.Post, $"{Staff}/{ended}/stock-adjustments",
            new StockAdjustmentInput(1, "Too late"));
        await AssertProblemAsync(late, HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION");
        Assert.Equal(DealStatus.Scheduled, (await database.Deals.AsNoTracking().SingleAsync(deal => deal.Id == ended)).Status);
    }

    [Fact]
    public async Task AdjustmentPreservesAllocatedStockAndReconcilesEveryBalance()
    {
        var adminId = await CreateAccountAsync("admin@example.test", BusinessRoles.Admin);
        var customerId = await CreateAccountAsync("customer@example.test", BusinessRoles.Customer);
        using var admin = await SignInAsync("admin@example.test");
        var now = await NowAsync();
        var id = await InsertScheduledAsync(adminId, now.AddHours(-1), now.AddHours(1), stock: 10);

        await using var database = postgres.CreateRuntimeContext();
        await using (var transaction = await database.Database.BeginTransactionAsync())
        {
            await database.Deals.FromSql($"SELECT * FROM public.deals WHERE id = {id} FOR UPDATE").SingleAsync();
            var inventory = await database.DealInventories.SingleAsync();
            var held = Reservation.Create(Guid.NewGuid(), id, customerId, 2, 10m, "USD", now, now.AddMinutes(5));
            var sold = Reservation.Create(Guid.NewGuid(), id, customerId, 3, 10m, "USD", now, now.AddMinutes(5));
            sold.ClaimPayment(now);
            sold.ConfirmPayment(now);
            database.AddRange(held, sold);
            foreach (var reservation in new[] { held, sold })
            {
                database.StockLedgerEntries.Add(StockLedgerEntry.Create(Guid.NewGuid(), id, reservation.Id,
                    customerId, ActorType.User, StockMovementType.Reserve, inventory.Reserve(reservation.Quantity, now), "Reserve fixture", now));
            }
            database.StockLedgerEntries.Add(StockLedgerEntry.Create(Guid.NewGuid(), id, sold.Id, null, ActorType.System,
                StockMovementType.Confirm, inventory.Confirm(sold.Quantity, now), "Confirm fixture", now));
            await database.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        var adjusted = await ReadAsync<StaffDealDto>(await admin.SendAsync(HttpMethod.Post,
            $"{Staff}/{id}/stock-adjustments", new StockAdjustmentInput(-2, "May remove available stock only")));
        Assert.Equal(8, adjusted.Inventory.TotalStock);
        Assert.Equal(3, adjusted.Inventory.AvailableStock);
        Assert.Equal(2, adjusted.Inventory.HeldStock);
        Assert.Equal(3, adjusted.Inventory.SoldStock);
        var ledger = await database.StockLedgerEntries.AsNoTracking().ToListAsync();
        Assert.Equal(adjusted.Inventory.TotalStock, ledger.Sum(entry => entry.TotalDelta));
        Assert.Equal(adjusted.Inventory.AvailableStock, ledger.Sum(entry => entry.AvailableDelta));
        Assert.Equal(adjusted.Inventory.HeldStock, ledger.Sum(entry => entry.HeldDelta));
        Assert.Equal(adjusted.Inventory.SoldStock, ledger.Sum(entry => entry.SoldDelta));
    }

    [Fact]
    public async Task LedgerFailureRollsBackDealAndInventoryWrites()
    {
        await CreateAccountAsync("admin@example.test", BusinessRoles.Admin);
        using var admin = await SignInAsync("admin@example.test");
        var now = await NowAsync();
        var existing = await CreateAsync(admin, MakeInput(now));
        await using var migration = postgres.CreateMigrationContext();
        await migration.Database.ExecuteSqlRawAsync("""
            ALTER TABLE public.stock_ledger ADD CONSTRAINT ck_test_reject_insert
            CHECK (reason NOT IN ('Initial stock', 'Fail ledger')) NOT VALID
            """);
        try
        {
            using var failedCreate = await admin.SendAsync(HttpMethod.Post, Staff, MakeInput(now) with { Title = "Failed" });
            Assert.Equal(HttpStatusCode.InternalServerError, failedCreate.StatusCode);
            Assert.DoesNotContain("ck_test_reject_insert", await failedCreate.Content.ReadAsStringAsync());
            using var failedAdjust = await admin.SendAsync(HttpMethod.Post, $"{Staff}/{existing.Deal.Id}/stock-adjustments",
                new StockAdjustmentInput(1, "Fail ledger"));
            Assert.Equal(HttpStatusCode.InternalServerError, failedAdjust.StatusCode);

            await using var database = postgres.CreateRuntimeContext();
            Assert.Equal(existing.Deal.Id, (await database.Deals.SingleAsync()).Id);
            Assert.Equal(existing.Inventory.TotalStock, (await database.DealInventories.SingleAsync()).TotalStock);
            Assert.Equal("Initial stock", (await database.StockLedgerEntries.SingleAsync()).Reason);
        }
        finally
        {
            await migration.Database.ExecuteSqlRawAsync(
                "ALTER TABLE public.stock_ledger DROP CONSTRAINT ck_test_reject_insert");
        }
    }

    [Fact]
    public async Task ExplicitDemoSeedIsIdempotentAcrossConcurrentRuns()
    {
        await using var scope = _api.Services.CreateAsyncScope();
        var accounts = scope.ServiceProvider.GetRequiredService<DemoAccountSeeder>();
        await accounts.SeedAsync(_password, _password, _password, _password, CancellationToken.None);
        await using var otherScope = _api.Services.CreateAsyncScope();
        var seeder = scope.ServiceProvider.GetRequiredService<DemoDealSeeder>();
        var otherSeeder = otherScope.ServiceProvider.GetRequiredService<DemoDealSeeder>();
        Assert.Equal(new[] { 0, 3 }, (await Task.WhenAll(seeder.SeedAsync(CancellationToken.None),
            otherSeeder.SeedAsync(CancellationToken.None))).Order());

        await using var database = postgres.CreateRuntimeContext();
        var seeded = await database.Deals.AsNoTracking().ToArrayAsync();
        Assert.Equal(new[] { DealStatus.Scheduled, DealStatus.Live, DealStatus.SoldOut },
            seeded.Select(deal => deal.Status).Order());
        Assert.Single(seeded.Select(deal => deal.CreatedByUserId).Distinct());
        using var admin = await SignInAsync("admin@dealdrop.test");
        var id = seeded.Single(deal => deal.Status == DealStatus.SoldOut).Id;
        var adjusted = await ReadAsync<StaffDealDto>(await admin.SendAsync(HttpMethod.Post,
            $"{Staff}/{id}/stock-adjustments", new StockAdjustmentInput(1, "Reviewer adjustment")));
        Assert.Equal("Live", adjusted.Deal.Status);

        Assert.Equal(0, await seeder.SeedAsync(CancellationToken.None));
        Assert.Equal(3, await database.Deals.CountAsync());
        Assert.Equal(1, await database.DealInventories.Where(value => value.DealId == id).Select(value => value.TotalStock).SingleAsync());
        Assert.Equal(3, await database.StockLedgerEntries.CountAsync(entry => entry.MovementType == StockMovementType.InitialStock));
        Assert.Equal(4, await database.StockLedgerEntries.CountAsync());
    }

    private async Task<Guid> CreateAccountAsync(string email, string role)
    {
        await using var scope = _api.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<DealDropUser>>();
        var now = await NowAsync();
        var user = new DealDropUser
        {
            Id = Guid.NewGuid(), Email = email, UserName = email, FullName = "Deal reviewer",
            IsActive = true, CreatedAt = now, UpdatedAt = now
        };
        Assert.True((await users.CreateAsync(user, _password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        return user.Id;
    }

    private async Task<TestBrowser> SignInAsync(string email)
    {
        var browser = _api.CreateBrowser();
        using var response = await browser.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new { email, password = _password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await browser.GetCsrfAsync();
        return browser;
    }

    private async Task<DateTimeOffset> NowAsync()
    {
        await using var database = postgres.CreateRuntimeContext();
        return await database.Database.SqlQuery<DateTimeOffset>($"SELECT clock_timestamp() AS \"Value\"").SingleAsync();
    }

    private async Task<Guid> InsertScheduledAsync(Guid owner, DateTimeOffset goLiveAt, DateTimeOffset endAt, int stock)
    {
        var id = Guid.NewGuid();
        var createdAt = goLiveAt.AddMinutes(-1);
        var deal = Deal.Create(id, owner, "Lifecycle fixture", "Synthetic deal", "https://example.test/image.png",
            15m, 10m, "USD", goLiveAt, endAt, 2, 300, createdAt);
        deal.Schedule(createdAt);
        var (inventory, delta) = DealInventory.Initialize(id, stock, createdAt);

        await using var database = postgres.CreateRuntimeContext();
        database.AddRange(deal, inventory, StockLedgerEntry.Create(Guid.NewGuid(), id, null, null, ActorType.System,
            StockMovementType.InitialStock, delta, "Fixture initial stock", createdAt));
        await database.SaveChangesAsync();
        return id;
    }

    private static CreateDealInput MakeInput(DateTimeOffset now, int stock = 10) =>
        new("Coffee grinder", "A small manual grinder", "https://example.test/grinder.png", 40m, 29m, "USD",
            now.AddHours(1), now.AddHours(2), 2, 300, stock);

    private static Task<StaffDealDto> CreateAsync(TestBrowser browser, CreateDealInput input) =>
        CreatedAsync(browser.SendAsync(HttpMethod.Post, Staff, input));

    private static async Task<StaffDealDto> CreatedAsync(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<StaffDealDto>())!;
        Assert.EndsWith($"/{created.Deal.Id}", response.Headers.Location?.ToString());
        return created;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<T>())!;
        }
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(code, problem.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("traceId").GetString()));
    }
}
