using System.Net;
using System.Text.Json;
using DealDrop.Application.Accounts;
using DealDrop.Application.Deals;
using DealDrop.Application.Payments;
using DealDrop.Application.Reservations;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace DealDrop.IntegrationTests;

public sealed partial class ReservationApiTests
{
    [Fact]
    public async Task ReconciliationUsesStaffOwnershipAndRevocableSessions()
    {
        var owner = await AccountAsync("owner", BusinessRoles.DealManager);
        var other = await AccountAsync("manager", BusinessRoles.DealManager);
        var admin = await AccountAsync("admin", BusinessRoles.Admin);
        var customer = await AccountAsync("customer", BusinessRoles.Customer);
        var deal = await DealAsync(owner.Id, 0, draft: true);
        using var staff = await SignInAsync(owner.Email);
        using var adminBrowser = await SignInAsync(admin.Email);
        using var otherBrowser = await SignInAsync(other.Email);
        using var customerBrowser = await SignInAsync(customer.Email);
        using var anonymous = _api.CreateBrowser();
        var path = ReconciliationPath(deal);
        var before = await NowAsync();

        using var response = await staff.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        var report = JsonSerializer.Deserialize<InventoryReconciliationDto>(json, JsonSerializerOptions.Web)!;
        Assert.Equal((deal, "Test deal"), (report.DealId, report.DealTitle));
        Assert.InRange(report.ReconciledAt, before, await NowAsync());
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var contract = JsonDocument.Parse(json);
        Assert.Equal("0", contract.RootElement.GetProperty("expected").GetProperty("totalStock").GetString());
        await AssertReconciledStockAsync(adminBrowser, deal, new StockBalances(0, 0, 0, 0));
        using var alias = await adminBrowser.GetAsync($"/api/v1/staff/deals/{deal}/reconciliation");
        Assert.True((await BodyAsync<InventoryReconciliationDto>(alias, 200)).IsConsistent);

        using var foreign = await otherBrowser.GetAsync(path);
        using var missing = await otherBrowser.GetAsync(ReconciliationPath(Guid.NewGuid()));
        await ProblemAsync(foreign, 404, "RESOURCE_NOT_FOUND");
        await ProblemAsync(missing, 404, "RESOURCE_NOT_FOUND");
        using var denied = await customerBrowser.GetAsync(path);
        await ProblemAsync(denied, 403, "FORBIDDEN");
        using var unsigned = await anonymous.GetAsync(path);
        await ProblemAsync(unsigned, 401, "UNAUTHENTICATED");

        var token = staff.SessionToken!;
        using var logout = await staff.SendAsync(HttpMethod.Post, "/api/v1/auth/logout");
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        anonymous.SetSessionToken(token);
        using var revoked = await anonymous.GetAsync(path);
        await ProblemAsync(revoked, 401, "UNAUTHENTICATED");
    }

    [Fact]
    public async Task ReconciliationFollowsReservationPaymentAndAdjustmentLifecycleWithoutWriting()
    {
        var owner = await AccountAsync("owner", BusinessRoles.DealManager);
        var admin = await AccountAsync("admin", BusinessRoles.Admin);
        var customer = await AccountAsync("customer", BusinessRoles.Customer);
        var deal = await DealAsync(owner.Id, 4);
        using var staff = await SignInAsync(admin.Email);
        using var browser = await SignInAsync(customer.Email);

        await AssertReconciledStockAsync(staff, deal, new StockBalances(4, 4, 0, 0));
        using var first = await ReserveAsync(browser, deal, 2, "first");
        var firstId = (await BodyAsync<HoldReceipt>(first, 201)).Id;
        await AssertReconciledStockAsync(staff, deal, new StockBalances(4, 2, 2, 0));
        using var cancelled = await browser.SendAsync(HttpMethod.Post, $"/api/v1/reservations/{firstId}/cancel");
        await BodyAsync<ReservationDto>(cancelled, 200);
        await AssertReconciledStockAsync(staff, deal, new StockBalances(4, 4, 0, 0));

        using var second = await ReserveAsync(browser, deal, 1, "second");
        var secondId = (await BodyAsync<HoldReceipt>(second, 201)).Id;
        await ReachHoldDeadlineAsync(secondId);
        await AssertReconciledStockAsync(staff, deal, new StockBalances(4, 3, 1, 0));
        Assert.Equal(1, await ExpireAsync(10));
        await AssertReconciledStockAsync(staff, deal, new StockBalances(4, 4, 0, 0));

        using var third = await ReserveAsync(browser, deal, 2, "third");
        var thirdId = (await BodyAsync<HoldReceipt>(third, 201)).Id;
        PaymentProvider.Respond = (_, _) => Task.FromResult<ChargeResult?>(null);
        using var pay = await PayAsync(browser, thirdId, TimeoutCard, "payment");
        await BodyAsync<PaymentDto>(pay, 202);
        await ReachHoldDeadlineAsync(thirdId);
        Assert.Equal(0, await ExpireAsync(10));
        var beforePendingRead = await StoredInventoryStateAsync();
        await AssertReconciledStockAsync(staff, deal, new StockBalances(4, 2, 2, 0));
        Assert.Equal(beforePendingRead, await StoredInventoryStateAsync());

        PaymentProvider.Record(Assert.Single(PaymentProvider.Submissions).Key, "Approved");
        await MakePaymentDueAsync();
        Assert.Equal(1, await ReconcileAsync());
        await AssertReconciledStockAsync(staff, deal, new StockBalances(4, 2, 0, 2));
        using var adjustment = await staff.SendAsync(HttpMethod.Post, $"/api/v1/staff/deals/{deal}/stock-adjustments",
            new { quantityDelta = 3, reason = "New delivery" });
        await BodyAsync<StaffDealDto>(adjustment, 200);
        var beforeFinalRead = await StoredInventoryStateAsync();
        await AssertReconciledStockAsync(staff, deal, new StockBalances(7, 5, 0, 2));
        Assert.Equal(beforeFinalRead, await StoredInventoryStateAsync());
    }

    [Fact]
    public async Task ReconciliationReportsOutOfSyncInventoryAndReservationTotalsWithoutRepairing()
    {
        var owner = await AccountAsync("owner", BusinessRoles.DealManager);
        var deal = await DealAsync(owner.Id, 4);
        using var staff = await SignInAsync(owner.Email);
        await using var fixture = _postgres.CreateMigrationContext();
        await fixture.Database.ExecuteSqlAsync($"""
            UPDATE public.deal_inventory SET available_stock = 2, held_stock = 1, sold_stock = 1 WHERE deal_id = {deal}
            """);
        var before = await StoredInventoryStateAsync();

        using var response = await staff.GetAsync(ReconciliationPath(deal));
        var report = await BodyAsync<InventoryReconciliationDto>(response, 200);

        Assert.False(report.IsConsistent);
        Assert.Equal(new StockBalances(4, 2, 1, 1), report.Actual);
        Assert.Equal(new StockBalances(4, 4, 0, 0), report.Expected);
        Assert.Equal(new StockBalances(0, -2, 1, 1), report.Differences);
        Assert.Equal(new InventoryReconciliationChecks(true, true, true, true, false, false, false), report.Invariants);
        Assert.Equal(3, report.Discrepancies.Count);
        Assert.Equal(before, await StoredInventoryStateAsync());
    }

    [Fact]
    public async Task ReconciliationDetectsEmptyLedgerAndMissingInventoryAndUsesWideLedgerTotals()
    {
        var owner = await AccountAsync("owner", BusinessRoles.DealManager);
        var deal = await DealAsync(owner.Id, 0);
        var unrelated = await DealAsync(owner.Id, 17);
        using var staff = await SignInAsync(owner.Email);
        await using var fixture = _postgres.CreateMigrationContext();
        await fixture.Database.ExecuteSqlAsync($"DELETE FROM public.stock_ledger WHERE deal_id = {deal}");
        using var empty = await staff.GetAsync(ReconciliationPath(deal));
        var emptyReport = await BodyAsync<InventoryReconciliationDto>(empty, 200);
        Assert.False(emptyReport.IsConsistent);
        Assert.True(emptyReport.Invariants.LedgerMatchesInventory);
        Assert.False(emptyReport.Invariants.LedgerInitialized);
        Assert.Equal(new StockBalances(0, 0, 0, 0), emptyReport.Expected);

        // Both entries fit the column types, but the aggregate exceeds Int32.
        await fixture.Database.ExecuteSqlAsync($"""
            INSERT INTO public.stock_ledger
                (id, deal_id, actor_type, movement_type, reason, total_delta, available_delta, held_delta, sold_delta, created_at)
            VALUES
                (gen_random_uuid(), {deal}, 'System', 'InitialStock', 'Isolated fixture', 2000000000, 2000000000, 0, 0, clock_timestamp()),
                (gen_random_uuid(), {deal}, 'System', 'Adjustment', 'Isolated fixture', 2000000000, 2000000000, 0, 0, clock_timestamp())
            """);
        using var drift = await staff.GetAsync(ReconciliationPath(deal));
        var driftReport = await BodyAsync<InventoryReconciliationDto>(drift, 200);
        Assert.False(driftReport.IsConsistent);
        Assert.True(driftReport.Invariants.LedgerInitialized);
        Assert.Equal(new StockBalances(4_000_000_000, 4_000_000_000, 0, 0), driftReport.Expected);
        Assert.Equal(new StockBalances(-4_000_000_000, -4_000_000_000, 0, 0), driftReport.Differences);
        await AssertReconciledStockAsync(staff, unrelated, new StockBalances(17, 17, 0, 0));

        await fixture.Database.ExecuteSqlAsync($"DELETE FROM public.deal_inventory WHERE deal_id = {deal}");
        using var noInventory = await staff.GetAsync(ReconciliationPath(deal));
        var missingReport = await BodyAsync<InventoryReconciliationDto>(noInventory, 200);
        Assert.False(missingReport.IsConsistent);
        Assert.False(missingReport.Invariants.InventoryPresent);
        Assert.Null(missingReport.Invariants.LedgerMatchesInventory);
        Assert.Null(missingReport.Actual);
        Assert.Null(missingReport.Differences);
    }

    [Fact]
    public async Task ReconciliationReadsCommittedStockWhileWritersAreActive()
    {
        var owner = await AccountAsync("owner", BusinessRoles.DealManager);
        var customer = await AccountAsync("customer", BusinessRoles.Customer);
        var deal = await DealAsync(owner.Id, 2);
        using var staff = await SignInAsync(owner.Email);
        using var browser = await SignInAsync(customer.Email);
        await using var writer = _postgres.CreateRuntimeContext();
        await using (var transaction = await writer.Database.BeginTransactionAsync())
        {
            await writer.Database.ExecuteSqlAsync($"SELECT id FROM public.deals WHERE id = {deal} FOR UPDATE");
            await writer.Database.ExecuteSqlAsync($"""
                UPDATE public.deal_inventory SET total_stock = 3, available_stock = 3 WHERE deal_id = {deal}
                """);
            await AssertReconciledStockAsync(staff, deal, new StockBalances(2, 2, 0, 0))
                .WaitAsync(TimeSpan.FromSeconds(15));
            await transaction.RollbackAsync();
        }

        async Task ChangeStockAsync()
        {
            for (var index = 0; index < 6; index++)
            {
                using var reserve = await ReserveAsync(browser, deal, 2, $"hold-{index}");
                var hold = await BodyAsync<HoldReceipt>(reserve, 201);
                using var cancel = await browser.SendAsync(HttpMethod.Post, $"/api/v1/reservations/{hold.Id}/cancel");
                await BodyAsync<ReservationDto>(cancel, 200);
            }
        }

        async Task CheckStockAsync()
        {
            for (var index = 0; index < 16; index++)
            {
                using var response = await staff.GetAsync(ReconciliationPath(deal));
                var report = await BodyAsync<InventoryReconciliationDto>(response, 200);
                Assert.True(report.IsConsistent, string.Join(" ", report.Discrepancies));
                Assert.Contains(report.Actual, new[] { new StockBalances(2, 2, 0, 0), new StockBalances(2, 0, 2, 0) });
            }
        }

        await Task.WhenAll(ChangeStockAsync(), CheckStockAsync());
        await AssertReconciledStockAsync(staff, deal, new StockBalances(2, 2, 0, 0));
    }

    private static string ReconciliationPath(Guid deal) => $"/api/v1/staff/deals/{deal}/inventory/reconciliation";

    [Fact]
    public async Task ReconciliationOpenApiDocumentsExactQuantityStringsAndProblemDetails()
    {
        await using var api = _api.WithWebHostBuilder(builder => builder.UseEnvironment("Development"));
        using var anonymous = api.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });
        using var response = await anonymous.GetAsync("/openapi/v1.json");
        var openApi = await BodyAsync<JsonElement>(response, 200);
        var paths = openApi.GetProperty("paths");
        var responses = paths.GetProperty("/api/v1/staff/deals/{id}/inventory/reconciliation")
            .GetProperty("get").GetProperty("responses");
        Assert.True(responses.TryGetProperty("200", out _));
        foreach (var status in new[] { "401", "403", "404" })
        {
            Assert.True(responses.GetProperty(status).GetProperty("content")
                .TryGetProperty("application/problem+json", out _));
        }

        Assert.True(paths.TryGetProperty("/api/v1/staff/deals/{id}/reconciliation", out _));
        var schemas = openApi.GetProperty("components").GetProperty("schemas");
        foreach (var schemaName in new[] { "StockBalances", "ReservationStockTotals" })
        {
            foreach (var property in schemas.GetProperty(schemaName).GetProperty("properties").EnumerateObject())
            {
                Assert.Equal("string", property.Value.GetProperty("type").GetString());
            }
        }
    }

    private static async Task AssertReconciledStockAsync(TestBrowser staff, Guid deal, StockBalances expected)
    {
        using var response = await staff.GetAsync(ReconciliationPath(deal));
        var report = await BodyAsync<InventoryReconciliationDto>(response, 200);
        Assert.True(report.IsConsistent, string.Join(" ", report.Discrepancies));
        Assert.Empty(report.Discrepancies);
        Assert.Equal(expected, report.Actual);
        Assert.Equal(expected, report.Expected);
        Assert.Equal(new StockBalances(0, 0, 0, 0), report.Differences);
        Assert.Equal(new ReservationStockTotals(expected.HeldStock, expected.SoldStock), report.ReservationTotals);
        Assert.Equal(new InventoryReconciliationChecks(true, true, true, true, true, true, true), report.Invariants);
    }

    private async Task<string> StoredInventoryStateAsync()
    {
        await using var db = _postgres.CreateRuntimeContext();
        return await db.Database.SqlQuery<string>($"""
            SELECT jsonb_build_array(
                (SELECT jsonb_agg(i ORDER BY deal_id) FROM public.deal_inventory i),
                (SELECT jsonb_agg(r ORDER BY id) FROM public.reservations r),
                (SELECT jsonb_agg(p ORDER BY id) FROM public.payment_attempts p),
                (SELECT jsonb_agg(o ORDER BY id) FROM public.orders o),
                (SELECT jsonb_agg(l ORDER BY id) FROM public.stock_ledger l),
                (SELECT jsonb_agg(h ORDER BY id) FROM public.reservation_status_history h)
            )::text AS "Value"
            """).SingleAsync();
    }
}
