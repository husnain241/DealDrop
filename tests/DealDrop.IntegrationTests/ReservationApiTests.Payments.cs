using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using DealDrop.Application.Accounts;
using DealDrop.Application.Payments;
using DealDrop.Application.Reservations;
using DealDrop.Domain.Inventory;
using DealDrop.Domain.Payments;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DealDrop.IntegrationTests;

public sealed partial class ReservationApiTests
{
    private const string ApprovedCard = "4242424242424242";
    private const string DeclinedCard = "4000000000000002";
    private const string TimeoutCard = "4000000000000119";
    private PaymentProviderProbe PaymentProvider => _api.Services.GetRequiredService<PaymentProviderProbe>();

    [Fact]
    public async Task PaymentHistoryReturnsAnEmptyPageOnlyForTheReservationOwner()
    {
        var (browser, _, hold) = await PaymentHoldAsync();
        using var customer = browser;
        var outsider = await AccountAsync("outsider", BusinessRoles.Customer);
        var manager = await AccountAsync("manager", BusinessRoles.DealManager);
        using var other = await SignInAsync(outsider.Email);
        using var staff = await SignInAsync(manager.Email);
        using var anonymous = _api.CreateBrowser();
        var path = PaymentPath(hold);

        using var result = await customer.GetAsync(path);
        var page = await BodyAsync<ReservationPage<PaymentDto>>(result, 200);
        Assert.Empty(page.Items);
        Assert.Equal((1, 20, 0), (page.Page, page.PageSize, page.TotalCount));

        using var foreign = await other.GetAsync(path);
        await ProblemAsync(foreign, 404, "RESOURCE_NOT_FOUND");
        using var missing = await customer.GetAsync(PaymentPath(Guid.NewGuid()));
        await ProblemAsync(missing, 404, "RESOURCE_NOT_FOUND");
        using var staffRead = await staff.GetAsync(path);
        await ProblemAsync(staffRead, 403, "FORBIDDEN");
        using var noSession = await anonymous.GetAsync(path);
        await ProblemAsync(noSession, 401, "UNAUTHENTICATED");
    }

    [Fact]
    public async Task PaymentApprovalUsesSnapshotAndConcealsOrdersAndAttemptsFromOtherAccounts()
    {
        var (browser, deal, hold) = await PaymentHoldAsync();
        using var customer = browser;
        var outsider = await AccountAsync("outsider", BusinessRoles.Customer);
        var manager = await AccountAsync("manager", BusinessRoles.DealManager);
        using var other = await SignInAsync(outsider.Email);
        using var staff = await SignInAsync(manager.Email);
        using var anonymous = _api.CreateBrowser();
        using var anonymousRead = await anonymous.GetAsync("/api/v1/orders/me");
        await ProblemAsync(anonymousRead, 401, "UNAUTHENTICATED");
        using var staffPayment = await PayAsync(staff, hold, ApprovedCard, "pay");
        await ProblemAsync(staffPayment, 403, "FORBIDDEN");
        using var foreignPayment = await PayAsync(other, hold, ApprovedCard, "pay");
        await ProblemAsync(foreignPayment, 404, "RESOURCE_NOT_FOUND");
        using var noCsrf = await PayAsync(customer, hold, ApprovedCard, "pay", useCsrf: false);
        await ProblemAsync(noCsrf, 400, "CSRF_VALIDATION_FAILED");
        using var noKey = await PayAsync(customer, hold, ApprovedCard, null);
        await ProblemAsync(noKey, 400, "VALIDATION_FAILED");
        using var invalid = await PayAsync(customer, hold, "4111111111111111", "pay");
        await ProblemAsync(invalid, 400, "INVALID_TEST_CARD");
        using var tampered = await customer.SendAsync(HttpMethod.Post, PaymentPath(hold),
            new { testCardNumber = ApprovedCard, amount = 1 }, idempotencyKey: "pay");
        await ProblemAsync(tampered, 400, "VALIDATION_FAILED");
        Assert.Empty(PaymentProvider.Submissions);

        await using var db = _postgres.CreateRuntimeContext();
        await db.Database.ExecuteSqlAsync($"UPDATE public.deals SET end_at = clock_timestamp() WHERE id = {deal}");
        using var result = await PayAsync(customer, hold, ApprovedCard, "pay");
        var payment = await BodyAsync<PaymentDto>(result, 200);
        Assert.Equal(("Approved", 15m, "USD", "4242"), (payment.Status, payment.Amount, payment.Currency, payment.CardLastFour));
        var submission = Assert.Single(PaymentProvider.Submissions);
        Assert.Equal(new ChargeRequest(hold, 15m, "USD", "Approved", "4242"), submission.Request);
        using var replay = await PayAsync(customer, hold, ApprovedCard, "pay");
        Assert.Equal(payment, await BodyAsync<PaymentDto>(replay, 200));
        using var conflict = await PayAsync(customer, hold, DeclinedCard, "pay");
        await ProblemAsync(conflict, 409, "IDEMPOTENCY_CONFLICT");
        using var extra = await PayAsync(customer, hold, ApprovedCard, "new");
        await ProblemAsync(extra, 409, "INVALID_STATE_TRANSITION");

        using var attempts = await customer.GetAsync(PaymentPath(hold));
        Assert.Equal(payment, Assert.Single((await BodyAsync<ReservationPage<PaymentDto>>(attempts, 200)).Items));
        using var orders = await customer.GetAsync("/api/v1/orders/me");
        var order = Assert.Single((await BodyAsync<ReservationPage<OrderDto>>(orders, 200)).Items);
        Assert.Equal("Test deal", order.DealTitle);
        Assert.Equal(1, order.Quantity);
        Assert.Equal(15m, order.UnitPrice);
        Assert.Equal((hold, payment.Id, 15m, "USD"), (order.ReservationId, order.PaymentAttemptId, order.TotalAmount, order.Currency));
        using var orderDetail = await customer.GetAsync($"/api/v1/orders/{order.Id}");
        Assert.Equal(order, await BodyAsync<OrderDto>(orderDetail, 200));
        foreach (var path in new[] { PaymentPath(hold), $"/api/v1/payments/{payment.Id}", $"/api/v1/orders/{order.Id}" })
        {
            using var hidden = await other.GetAsync(path);
            await ProblemAsync(hidden, 404, "RESOURCE_NOT_FOUND");
        }
        Assert.Single(PaymentProvider.Submissions);
        await AssertInventoryAsync(deal, 1, 0, 0, 1);
        Assert.Equal(1, await db.Orders.CountAsync());
        Assert.Equal(1, await db.StockLedgerEntries.CountAsync(item => item.MovementType == StockMovementType.Confirm));
        Assert.Equal(new[] { "Held", "PaymentPending", "Confirmed" }, await PaymentHistoryAsync(customer, hold));
        var stored = await db.IdempotencyRecords.SingleAsync(item => item.Operation == "Pay");
        Assert.DoesNotContain(ApprovedCard, JsonSerializer.Serialize(stored));
        Assert.DoesNotContain(submission.Key, stored.ResponseBody!);
        var fullCardPattern = $"{ApprovedCard}|{DeclinedCard}|{TimeoutCard}|4111111111111111";
        Assert.False(await db.Database.SqlQuery<bool>($"""
            SELECT (EXISTS (SELECT 1 FROM public.payment_attempts p WHERE row_to_json(p)::text ~ {fullCardPattern})
                OR EXISTS (SELECT 1 FROM public.idempotency_records r WHERE row_to_json(r)::text ~ {fullCardPattern})) AS "Value"
            """).SingleAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DefinitiveDeclineUsesOriginalDeadlineAndRequiresANewKey(bool expired)
    {
        var (browser, deal, hold) = await PaymentHoldAsync();
        using var customer = browser;
        await using var db = _postgres.CreateRuntimeContext();
        var originalDeadline = await db.Reservations.Where(item => item.Id == hold).Select(item => item.ExpiresAt).SingleAsync();
        PaymentProvider.Respond = async (payment, _) =>
        {
            if (expired)
            {
                await ReachHoldDeadlineAsync(hold);
            }
            return PaymentProvider.Record(payment.Key, "Declined");
        };
        using var result = await PayAsync(customer, hold, DeclinedCard, "decline");
        await ProblemAsync(result, 422, "PAYMENT_DECLINED");
        using var replay = await PayAsync(customer, hold, DeclinedCard, "decline");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, replay.StatusCode);
        Assert.Equal(await result.Content.ReadAsStringAsync(), await replay.Content.ReadAsStringAsync());
        Assert.Single(PaymentProvider.Submissions);
        var reservation = await db.Reservations.AsNoTracking().SingleAsync(item => item.Id == hold);
        Assert.Equal(expired ? "Expired" : "Held", reservation.Status.ToString());
        await AssertInventoryAsync(deal, 1, expired ? 1 : 0, expired ? 0 : 1, 0);
        Assert.Empty(await db.Orders.ToListAsync());
        if (!expired)
        {
            Assert.Equal(originalDeadline, reservation.ExpiresAt);
        }
        PaymentProvider.Respond = null;
        using var retry = await PayAsync(customer, hold, ApprovedCard, "another-key");
        Assert.Equal(expired ? HttpStatusCode.Conflict : HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal(expired ? 1 : 2, PaymentProvider.Submissions.Count);
        Assert.Equal(expired ? 1 : 0, await db.StockLedgerEntries.CountAsync(item => item.MovementType == StockMovementType.Expire));
    }

    [Fact]
    public async Task ConcurrentPaymentsAndCancellationKeepOnePaymentAndReplayTheFirstCommittedResponse()
    {
        var (browser, deal, hold) = await PaymentHoldAsync();
        using var customer = browser;
        var sent = new TaskCompletionSource<ProviderPayment>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        PaymentProvider.Respond = async (payment, token) =>
        {
            sent.SetResult(payment);
            await release.Task.WaitAsync(token);
            return PaymentProvider.Record(payment.Key, "Approved");
        };
        var initial = PayAsync(customer, hold, ApprovedCard, "same");
        try
        {
            await sent.Task.WaitAsync(TimeSpan.FromSeconds(15));
            using var duplicate = await PayAsync(customer, hold, ApprovedCard, "same");
            var pending = await BodyAsync<PaymentDto>(duplicate, 202);
            using var competing = await PayAsync(customer, hold, ApprovedCard, "different");
            await ProblemAsync(competing, 409, "PAYMENT_ALREADY_PENDING");
            using var cancellation = await customer.SendAsync(HttpMethod.Post, $"/api/v1/reservations/{hold}/cancel");
            await ProblemAsync(cancellation, 409, "INVALID_STATE_TRANSITION");
            await AssertInventoryAsync(deal, 1, 0, 1, 0);
            release.SetResult();
            using var original = await initial;
            Assert.Equal(pending, await BodyAsync<PaymentDto>(original, 202));
            using var replay = await PayAsync(customer, hold, ApprovedCard, "same");
            Assert.Equal(pending, await BodyAsync<PaymentDto>(replay, 202));
            using var current = await customer.GetAsync($"/api/v1/payments/{pending.Id}");
            Assert.Equal("Approved", (await BodyAsync<PaymentDto>(current, 200)).Status);
        }
        finally
        {
            release.TrySetResult();
        }
        await AssertInventoryAsync(deal, 1, 0, 0, 1);
        Assert.Single(PaymentProvider.Submissions);
        await using var db = _postgres.CreateRuntimeContext();
        Assert.Equal(1, await db.PaymentAttempts.CountAsync());
        Assert.Equal(1, await db.Orders.CountAsync());
    }

    [Fact]
    public async Task PaymentRechecksDeadlineAfterWaitingForDealLock()
    {
        var (browser, deal, hold) = await PaymentHoldAsync();
        using var customer = browser;
        await using var holder = _postgres.CreateRuntimeContext();
        await using var observer = _postgres.CreateRuntimeContext();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var transaction = await holder.Database.BeginTransactionAsync(deadline.Token);
        await holder.Deals.FromSql($"SELECT * FROM public.deals WHERE id = {deal} FOR UPDATE").SingleAsync(deadline.Token);
        var payment = PayAsync(customer, hold, ApprovedCard, "deadline");
        while (!await observer.Database.SqlQuery<bool>($"""
            SELECT EXISTS (
                SELECT 1 FROM pg_stat_activity
                WHERE pid <> pg_backend_pid() AND wait_event_type = 'Lock'
                  AND query LIKE '%public.deals%' AND query LIKE '%FOR UPDATE%'
            ) AS "Value"
            """).SingleAsync(deadline.Token))
        {
            Assert.False(payment.IsCompleted);
        }
        await holder.Database.ExecuteSqlAsync($"UPDATE public.reservations SET expires_at = clock_timestamp() WHERE id = {hold}",
            deadline.Token);
        await transaction.CommitAsync(deadline.Token);
        var expires = ExpireAsync(100);
        using var result = await payment;
        await ProblemAsync(result, 409, "HOLD_EXPIRED");
        Assert.Equal(1, await expires + await ExpireAsync(100));
        Assert.Empty(PaymentProvider.Submissions);
        Assert.Empty(await observer.PaymentAttempts.ToListAsync());
        Assert.False(await observer.IdempotencyRecords.AnyAsync(item => item.Operation == "Pay"));
        await AssertInventoryAsync(deal, 1, 1, 0, 0);
    }

    [Fact]
    public async Task CancellationThatWinsPreventsACharge()
    {
        var (browser, deal, hold) = await PaymentHoldAsync();
        using var customer = browser;
        using var cancel = await customer.SendAsync(HttpMethod.Post, $"/api/v1/reservations/{hold}/cancel");
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        using var payment = await PayAsync(customer, hold, ApprovedCard, "after-cancel");
        await ProblemAsync(payment, 409, "INVALID_STATE_TRANSITION");
        Assert.Empty(PaymentProvider.Submissions);
        await AssertInventoryAsync(deal, 1, 1, 0, 0);
    }

    [Fact]
    public async Task TimeoutKeepsStockUntilLateApprovalAndConcurrentWorkersFinalizeOnce()
    {
        var (browser, deal, hold) = await PaymentHoldAsync();
        using var customer = browser;
        PaymentProvider.Respond = (_, _) => Task.FromResult<ChargeResult?>(null);
        using var result = await PayAsync(customer, hold, TimeoutCard, "timeout");
        var pending = await BodyAsync<PaymentDto>(result, 202);
        Assert.Equal("Pending", pending.Status);
        Assert.EndsWith($"/payments/{pending.Id}", result.Headers.Location?.ToString());
        var submission = Assert.Single(PaymentProvider.Submissions);
        PaymentProvider.Record(submission.Key, "Pending");
        await ReachHoldDeadlineAsync(hold);
        Assert.Equal(0, await ExpireAsync(100));
        await MakePaymentDueAsync();
        Assert.Equal(0, await ReconcileAsync());
        Assert.Equal(0, await ReconcileAsync());
        await AssertInventoryAsync(deal, 1, 0, 1, 0);

        PaymentProvider.Record(submission.Key, "Approved");
        await MakePaymentDueAsync();
        Assert.Equal(1, (await Task.WhenAll(ReconcileAsync(), ReconcileAsync())).Sum() + await ReconcileAsync());
        Assert.Single(PaymentProvider.Submissions);
        await AssertInventoryAsync(deal, 1, 0, 0, 1);
        using var replay = await PayAsync(customer, hold, TimeoutCard, "timeout");
        Assert.Equal(pending, await BodyAsync<PaymentDto>(replay, 202));
        using var current = await customer.GetAsync($"/api/v1/payments/{pending.Id}");
        Assert.Equal("Approved", (await BodyAsync<PaymentDto>(current, 200)).Status);
        await using var db = _postgres.CreateRuntimeContext();
        Assert.Equal(1, await db.Orders.CountAsync());
        Assert.Equal(1, await db.StockLedgerEntries.CountAsync(item => item.MovementType == StockMovementType.Confirm));
    }

    [Fact]
    public async Task ProviderOutageAndCancelledReconciliationRecoverWithoutResubmittingAnApprovedCharge()
    {
        var (browser, deal, hold) = await PaymentHoldAsync();
        using var customer = browser;
        PaymentProvider.Respond = (_, _) => Task.FromResult<ChargeResult?>(null);
        using var response = await PayAsync(customer, hold, ApprovedCard, "restart-after-outage");
        var pending = await BodyAsync<PaymentDto>(response, 202);
        var submission = Assert.Single(PaymentProvider.Submissions);
        await ReachHoldDeadlineAsync(hold);
        PaymentProvider.LookUp = (_, _) => Task.FromResult(default(ChargeLookup));
        var warnings = new List<Guid>();
        await MakePaymentDueAsync();
        Assert.Equal(0, await ReconcileAsync(reportOverdue: (id, _, _) => warnings.Add(id)));
        Assert.Empty(warnings);
        await using var db = _postgres.CreateRuntimeContext();
        await db.Database.ExecuteSqlAsync($"""
            UPDATE public.payment_attempts SET created_at = created_at - interval '2 minutes',
                updated_at = updated_at - interval '2 minutes' WHERE id = {pending.Id}
            """);
        await MakePaymentDueAsync();
        Assert.Equal(0, await ReconcileAsync(reportOverdue: (id, _, _) => warnings.Add(id)));
        await MakePaymentDueAsync();
        Assert.Equal(0, await ReconcileAsync(reportOverdue: (id, _, _) => warnings.Add(id)));
        Assert.Equal(pending.Id, Assert.Single(warnings));
        Assert.Equal(0, await ExpireAsync(100));
        await AssertInventoryAsync(deal, 1, 0, 1, 0);
        Assert.Empty(await db.Orders.ToListAsync());

        var charge = PaymentProvider.Record(submission.Key, "Approved");
        var lookupStarted = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        PaymentProvider.LookUp = async (key, token) =>
        {
            lookupStarted.TrySetResult(key);
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return new(false, charge);
        };
        await MakePaymentDueAsync();
        using var shutdown = new CancellationTokenSource();
        var interrupted = ReconcileAsync(shutdown.Token);
        try
        {
            Assert.Equal(submission.Key, await lookupStarted.Task.WaitAsync(TimeSpan.FromSeconds(15)));
            Assert.NotNull(await db.Deals.FromSql($"SELECT * FROM public.deals WHERE id = {deal} FOR UPDATE SKIP LOCKED")
                .AsNoTracking().SingleOrDefaultAsync());
        }
        finally
        {
            await shutdown.CancelAsync();
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await interrupted);
        Assert.Equal(PaymentStatus.Pending, (await db.PaymentAttempts.SingleAsync()).Status);
        Assert.Empty(await db.Orders.ToListAsync());
        await AssertInventoryAsync(deal, 1, 0, 1, 0);

        PaymentProvider.LookUp = null;
        await MakePaymentDueAsync();
        Assert.Equal(1, await ReconcileAsync());
        Assert.Single(PaymentProvider.Submissions);
        Assert.Single(await db.Orders.ToListAsync());
        Assert.Equal(new[] { "Held", "PaymentPending", "Confirmed" }, await PaymentHistoryAsync(customer, hold));
        await AssertInventoryAsync(deal, 1, 0, 0, 1);
    }

    [Fact]
    public async Task CrashBeforeProviderSubmissionRecoversWithTheSameSafeRequestAndKey()
    {
        var (browser, deal, hold) = await PaymentHoldAsync();
        using var customer = browser;
        PaymentProvider.Respond = (_, _) => throw new InvalidOperationException("Fixture stops dispatch before charge");
        using var lost = await PayAsync(customer, hold, ApprovedCard, "crashed");
        Assert.Equal(HttpStatusCode.InternalServerError, lost.StatusCode);
        var attempted = Assert.Single(PaymentProvider.Submissions);
        Assert.Empty(PaymentProvider.Charges);
        await AssertInventoryAsync(deal, 1, 0, 1, 0);
        PaymentProvider.Respond = null;
        await MakePaymentDueAsync();
        Assert.Equal(1, await ReconcileAsync());
        Assert.Equal(new[] { attempted, attempted }, PaymentProvider.Submissions);
        Assert.Single(PaymentProvider.Charges);
        using var replay = await PayAsync(customer, hold, ApprovedCard, "crashed");
        Assert.Equal(attempted.AttemptId, (await BodyAsync<PaymentDto>(replay, 200)).Id);
        await AssertInventoryAsync(deal, 1, 0, 0, 1);
    }

    [Fact]
    public async Task FailedFinalizationRollsBackAndRecoversAnAlreadyApprovedCharge()
    {
        var (browser, deal, hold) = await PaymentHoldAsync();
        using var customer = browser;
        await using var migration = _postgres.CreateMigrationContext();
        await migration.Database.ExecuteSqlRawAsync("""
            ALTER TABLE public.stock_ledger ADD CONSTRAINT ck_confirm_test_rollback
                CHECK (movement_type <> 'Confirm') NOT VALID
            """);
        try
        {
            using var rejected = await PayAsync(customer, hold, ApprovedCard, "failed-finalize");
            Assert.Equal(HttpStatusCode.InternalServerError, rejected.StatusCode);
            Assert.DoesNotContain("ck_confirm_test_rollback", await rejected.Content.ReadAsStringAsync());
            Assert.Single(PaymentProvider.Charges);
            await AssertInventoryAsync(deal, 1, 0, 1, 0);
            Assert.Equal(new[] { "Held", "PaymentPending" }, await PaymentHistoryAsync(customer, hold));
            await using var db = _postgres.CreateRuntimeContext();
            Assert.Equal(PaymentStatus.Pending, (await db.PaymentAttempts.SingleAsync()).Status);
            Assert.Equal(0, await db.Orders.CountAsync());
        }
        finally
        {
            await migration.Database.ExecuteSqlRawAsync("ALTER TABLE public.stock_ledger DROP CONSTRAINT ck_confirm_test_rollback");
        }
        await MakePaymentDueAsync();
        Assert.Equal(1, await ReconcileAsync());
        Assert.Single(PaymentProvider.Submissions);
        await AssertInventoryAsync(deal, 1, 0, 0, 1);
    }

    private async Task<(TestBrowser Browser, Guid Deal, Guid Hold)> PaymentHoldAsync()
    {
        var manager = await AccountAsync("owner", BusinessRoles.DealManager);
        var customer = await AccountAsync("customer", BusinessRoles.Customer);
        var deal = await DealAsync(manager.Id, 1);
        var browser = await SignInAsync(customer.Email);
        using var response = await ReserveAsync(browser, deal, 1, "hold");
        return (browser, deal, (await BodyAsync<HoldReceipt>(response, 201)).Id);
    }

    private async Task ReachHoldDeadlineAsync(Guid hold)
    {
        await using var db = _postgres.CreateRuntimeContext();
        await db.Database.ExecuteSqlAsync($"UPDATE public.reservations SET expires_at = clock_timestamp() WHERE id = {hold}");
    }

    private async Task MakePaymentDueAsync()
    {
        await using var db = _postgres.CreateRuntimeContext();
        await db.Database.ExecuteSqlRawAsync("""
            UPDATE public.payment_attempts SET next_reconciliation_at = clock_timestamp() WHERE status = 'Pending'
            """);
    }

    private async Task<int> ReconcileAsync(CancellationToken cancellationToken = default,
        Action<Guid, int, TimeSpan>? reportOverdue = null)
    {
        await using var scope = _api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PaymentReconciliation>()
            .ProcessDueAsync(reportOverdue ?? ((_, _, _) => { }), cancellationToken);
    }

    private static async Task<string[]> PaymentHistoryAsync(TestBrowser customer, Guid hold)
    {
        using var response = await customer.GetAsync($"/api/v1/reservations/{hold}/history");
        return (await BodyAsync<ReservationPage<ReservationHistoryDto>>(response, 200)).Items.Select(item => item.NewStatus).ToArray();
    }

    private static string PaymentPath(Guid hold) => $"/api/v1/reservations/{hold}/payments";

    private static Task<HttpResponseMessage> PayAsync(TestBrowser browser, Guid hold, string testCardNumber, string? key,
        bool useCsrf = true) => browser.SendAsync(HttpMethod.Post, PaymentPath(hold), new { testCardNumber },
        useCsrf: useCsrf, idempotencyKey: key);

    private sealed class PaymentProviderProbe : IPaymentProvider
    {
        internal ConcurrentQueue<ProviderPayment> Submissions { get; } = new();
        internal ConcurrentDictionary<string, ChargeResult> Charges { get; } = new();
        internal Func<ProviderPayment, CancellationToken, Task<ChargeResult?>>? Respond { get; set; }
        internal Func<string, CancellationToken, Task<ChargeLookup>>? LookUp { get; set; }

        internal ChargeResult Record(string key, string status) =>
            Charges.AddOrUpdate(key, _ => new(Guid.NewGuid(), status), (_, charge) => charge with { Status = status });

        public Task<ChargeResult?> SubmitAsync(ProviderPayment payment, CancellationToken cancellationToken)
        {
            Submissions.Enqueue(payment);
            return Respond?.Invoke(payment, cancellationToken) ??
                Task.FromResult<ChargeResult?>(Record(payment.Key, payment.Request.Scenario));
        }

        public Task<ChargeLookup> LookupAsync(string key, CancellationToken cancellationToken) =>
            LookUp?.Invoke(key, cancellationToken) ??
            Task.FromResult(Charges.TryGetValue(key, out var result) ? new ChargeLookup(false, result) : new(true, null));
    }
}
