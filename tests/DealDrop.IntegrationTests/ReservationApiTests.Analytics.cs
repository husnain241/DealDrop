using System.Globalization;
using System.Net;
using DealDrop.Application.Accounts;
using DealDrop.Application.Analytics;
using DealDrop.Application.Payments;
using DealDrop.Application.Reservations;
using Microsoft.EntityFrameworkCore;

namespace DealDrop.IntegrationTests;

public sealed partial class ReservationApiTests
{
    private const string AnalyticsOverview = "/api/v1/staff/analytics/overview";

    [Fact]
    public async Task AnalyticsReturnsBoundedEmptyResultsAndEnforcesStaffAccess()
    {
        var admin = await AccountAsync("admin", BusinessRoles.Admin);
        var customer = await AccountAsync("customer", BusinessRoles.Customer);
        using var staff = await SignInAsync(admin.Email);
        using var buyer = await SignInAsync(customer.Email);
        using var anonymous = _api.CreateBrowser();

        using var response = await staff.GetAsync(AnalyticsOverview);
        var report = await BodyAsync<AnalyticsReport>(response, 200);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(0, report.TotalDeals);
        Assert.Equal(0, report.ConfirmedOrders);
        Assert.Empty(report.TopDeals);
        Assert.Null(report.Inventory);
        Assert.Null(report.PaymentFailureRate);
        Assert.Equal(new AnalyticsWaitlist(0, 0, 0, 0), report.Waitlist);
        Assert.Null(report.OfferClaimConversionRate);
        Assert.Equal(30, report.Trends.Count);
        Assert.All(report.Trends, point => Assert.Equal((0L, null), (point.Reservations, point.Revenue)));
        Assert.Equal(TimeSpan.Zero, report.ObservedAt.Offset);
        Assert.Equal(TimeSpan.FromDays(30), report.Period.To - report.Period.From);
        using var invalid = await staff.GetAsync(AnalyticsOverview + "?granularity=hour");
        await ProblemAsync(invalid, 400, "VALIDATION_FAILED");
        using var wrongOffset = await staff.GetAsync(AnalyticsOverview +
            "?from=2026-12-01T00:00:00%2B05:00&to=2026-12-02T00:00:00Z");
        await ProblemAsync(wrongOffset, 400, "VALIDATION_FAILED");
        using var denied = await buyer.GetAsync(AnalyticsOverview);
        await ProblemAsync(denied, 403, "FORBIDDEN");
        using var unsigned = await anonymous.GetAsync(AnalyticsOverview);
        await ProblemAsync(unsigned, 401, "UNAUTHENTICATED");
        using var missing = await staff.GetAsync(DealAnalyticsPath(Guid.NewGuid()));
        await ProblemAsync(missing, 404, "RESOURCE_NOT_FOUND");
        var token = staff.SessionToken!;
        using var logout = await staff.SendAsync(HttpMethod.Post, "/api/v1/auth/logout");
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        anonymous.SetSessionToken(token);
        using var revoked = await anonymous.GetAsync(AnalyticsOverview);
        await ProblemAsync(revoked, 401, "UNAUTHENTICATED");
    }

    [Fact]
    public async Task AnalyticsKeepsCohortsPaymentsOrdersCurrenciesAndOwnersSeparate()
    {
        var admin = await AccountAsync("admin", BusinessRoles.Admin);
        var owner = await AccountAsync("manager", BusinessRoles.DealManager);
        var rival = await AccountAsync("rival", BusinessRoles.DealManager);
        var customer = await AccountAsync("customer", BusinessRoles.Customer);
        var usd = await DealAsync(owner.Id, 2, customerLimit: 10);
        var eur = await DealAsync(owner.Id, 3, customerLimit: 10);
        var foreign = await DealAsync(rival.Id, 1);
        await using var fixture = _postgres.CreateRuntimeContext();
        await fixture.Database.ExecuteSqlAsync($"UPDATE public.deals SET currency = 'EUR' WHERE id = {eur}");
        using var staff = await SignInAsync(admin.Email);
        using var manager = await SignInAsync(owner.Email);
        using var buyer = await SignInAsync(customer.Email);

        var cancelled = await HoldForAnalyticsAsync(buyer, usd, 2, "cancelled");
        using var cancellation = await buyer.SendAsync(HttpMethod.Post, $"/api/v1/reservations/{cancelled.Id}/cancel");
        await BodyAsync<ReservationDto>(cancellation, 200);
        var expired = await HoldForAnalyticsAsync(buyer, usd, 1, "expired");
        await ReachHoldDeadlineAsync(expired.Id);
        Assert.Equal(1, await ExpireAsync(10));
        var soldUsd = await HoldForAnalyticsAsync(buyer, usd, 1, "usd-sale");
        using var declined = await PayAsync(buyer, soldUsd.Id, DeclinedCard, "declined");
        await ProblemAsync(declined, 422, "PAYMENT_DECLINED");
        using var approved = await PayAsync(buyer, soldUsd.Id, ApprovedCard, "usd-approval");
        await BodyAsync<PaymentDto>(approved, 200);
        using var replay = await PayAsync(buyer, soldUsd.Id, ApprovedCard, "usd-approval");
        await BodyAsync<PaymentDto>(replay, 200);
        var soldEur = await HoldForAnalyticsAsync(buyer, eur, 1, "eur-sale");
        using var approvedEur = await PayAsync(buyer, soldEur.Id, ApprovedCard, "eur-approval");
        await BodyAsync<PaymentDto>(approvedEur, 200);
        var soldForeign = await HoldForAnalyticsAsync(buyer, foreign, 1, "foreign-sale");
        using var approvedForeign = await PayAsync(buyer, soldForeign.Id, ApprovedCard, "foreign-approval");
        await BodyAsync<PaymentDto>(approvedForeign, 200);
        var pending = await HoldForAnalyticsAsync(buyer, eur, 1, "pending");
        PaymentProvider.Respond = (_, _) => Task.FromResult<ChargeResult?>(null);
        using var uncertain = await PayAsync(buyer, pending.Id, TimeoutCard, "uncertain");
        await BodyAsync<PaymentDto>(uncertain, 202);

        var before = await StoredInventoryStateAsync();
        var all = await ReadAnalyticsAsync(staff, AnalyticsOverview);
        Assert.Equal((3L, 6L, 3L), (all.TotalDeals, all.TotalReservations, all.ConfirmedOrders));
        Assert.Equal(new AnalyticsPayments(3, 1, 1), all.Payments);
        Assert.Equal(25m, all.PaymentFailureRate);
        Assert.Equal(50m, all.ReservationConversionRate);
        Assert.Equal(16.67m, all.ReservationExpirationRate);
        Assert.Equal(("EUR", 15m, 1L), Sale(all.RevenueByCurrency[0]));
        Assert.Equal(("USD", 30m, 2L), Sale(all.RevenueByCurrency[1]));
        Assert.Equal("USD", all.TrendCurrency);
        Assert.Equal(30m, all.Trends.Sum(point => decimal.Parse(point.Revenue!, CultureInfo.InvariantCulture)));
        Assert.Equal(6L, all.Trends.Sum(point => point.Reservations));

        var own = await ReadAnalyticsAsync(manager, AnalyticsOverview + "?granularity=week&trendCurrency=EUR");
        Assert.Equal((2L, 5L, 2L), (own.TotalDeals, own.TotalReservations, own.ConfirmedOrders));
        Assert.Equal(new AnalyticsInventory(5, 2, 1, 2), own.Inventory);
        Assert.Equal(new AnalyticsPayments(2, 1, 1), own.Payments);
        Assert.Equal(40m, own.InventoryUtilization);
        Assert.Equal(15m, own.Trends.Sum(point => decimal.Parse(point.Revenue!, CultureInfo.InvariantCulture)));
        Assert.All(own.Trends, point => Assert.Equal(DayOfWeek.Monday, point.StartsAt.DayOfWeek));
        Assert.Equal(2, own.TopDeals.Count);
        Assert.DoesNotContain(own.TopDeals, item => item.DealId == foreign);
        using var forbiddenOverview = await manager.GetAsync(AnalyticsOverview + $"?dealId={foreign}");
        await ProblemAsync(forbiddenOverview, 404, "RESOURCE_NOT_FOUND");
        using var forbiddenDetail = await manager.GetAsync(DealAnalyticsPath(foreign));
        await ProblemAsync(forbiddenDetail, 404, "RESOURCE_NOT_FOUND");
        var soldOut = await ReadAnalyticsAsync(staff, AnalyticsOverview + "?status=SoldOut");
        Assert.Equal(1, soldOut.TotalDeals);
        Assert.Equal(foreign, Assert.Single(soldOut.TopDeals).DealId);

        var detail = await ReadAnalyticsAsync(manager, DealAnalyticsPath(usd));
        Assert.Equal("Live", detail.Deal?.Status);
        Assert.NotNull(detail.Deal?.FirstSoldOutAt);
        Assert.Equal(cancelled.CreatedAt, detail.Deal!.FirstSoldOutAt);
        Assert.True(detail.Deal.MinutesToFirstSellOut > 0);
        Assert.Equal(2, detail.Payments.Approved + detail.Payments.Declined);
        var bounded = await ReadAnalyticsAsync(manager, DealAnalyticsPath(usd) +
            $"?from={UtcBoundary(cancelled.CreatedAt)}&to={UtcBoundary(expired.CreatedAt)}");
        Assert.Equal(1, bounded.TotalReservations);
        Assert.Equal(new AnalyticsCount("Cancelled", 1), Assert.Single(bounded.ReservationStatuses));
        Assert.Equal(0, bounded.ConfirmedOrders);
        Assert.Equal(0, bounded.Payments.Declined);
        Assert.Equal(before, await StoredInventoryStateAsync());
    }

    [Fact]
    public async Task WaitlistAnalyticsUsesOfferIssuanceCohortAndKeepsUnclaimedOffersOutOfReservations()
    {
        var admin = await AccountAsync("analytics-admin", BusinessRoles.Admin);
        var owner = await AccountAsync("analytics-manager", BusinessRoles.DealManager);
        var otherOwner = await AccountAsync("analytics-other-manager", BusinessRoles.DealManager);
        var first = await AccountAsync("analytics-first", BusinessRoles.Customer);
        var second = await AccountAsync("analytics-second", BusinessRoles.Customer);
        var third = await AccountAsync("analytics-third", BusinessRoles.Customer);
        var fourth = await AccountAsync("analytics-fourth", BusinessRoles.Customer);
        var deal = await DealAsync(owner.Id, 1);
        var foreign = await DealAsync(otherOwner.Id, 0);
        using var staff = await SignInAsync(admin.Email);
        using var manager = await SignInAsync(owner.Email);
        using var firstBuyer = await SignInAsync(first.Email);
        using var secondBuyer = await SignInAsync(second.Email);
        using var thirdBuyer = await SignInAsync(third.Email);
        using var fourthBuyer = await SignInAsync(fourth.Email);

        var originalHold = await HoldForAnalyticsAsync(firstBuyer, deal, 1, "analytics-initial-hold");
        var claimed = await JoinWaitlistAsync(firstBuyer, deal, "analytics-claimed");
        var expired = await JoinWaitlistAsync(secondBuyer, deal, "analytics-expired");
        var alsoExpired = await JoinWaitlistAsync(thirdBuyer, deal, "analytics-also-expired");
        var declined = await JoinWaitlistAsync(fourthBuyer, deal, "analytics-declined");
        await JoinWaitlistAsync(firstBuyer, foreign, "analytics-foreign");

        await AddWaitlistStockAsync(staff, deal, quantity: 4);
        var offered = await ReadWaitlistAsync(firstBuyer, deal);
        var offerStart = Assert.IsType<DateTimeOffset>(offered.OfferedAt);
        Assert.True(offerStart > declined.CreatedAt);
        using var claim = await firstBuyer.SendAsync(HttpMethod.Post, ClaimWaitlistPath(claimed.Id));
        var reservation = await BodyAsync<ReservationDto>(claim, 200);
        await ReachOfferDeadlineAsync(expired.Id);
        await ReachOfferDeadlineAsync(alsoExpired.Id);
        await ProcessWaitlistAsync();
        using var leave = await fourthBuyer.SendAsync(HttpMethod.Delete, $"/api/v1/waitlist/{declined.Id}");
        Assert.Equal(HttpStatusCode.OK, leave.StatusCode);

        var own = await ReadAnalyticsAsync(manager, AnalyticsOverview);
        Assert.Equal(new AnalyticsWaitlist(4, 4, 1, 2), own.Waitlist);
        Assert.Equal(25m, own.OfferClaimConversionRate);
        Assert.Equal(2, own.TotalReservations);
        Assert.Equal(0, own.ConfirmedOrders);
        Assert.Equal(0m, own.ReservationConversionRate);
        var all = await ReadAnalyticsAsync(staff, AnalyticsOverview);
        Assert.Equal(new AnalyticsWaitlist(5, 4, 1, 2), all.Waitlist);

        var beforeOffers = await ReadAnalyticsAsync(manager, DealAnalyticsPath(deal) +
            $"?from={UtcBoundary(originalHold.CreatedAt)}&to={UtcBoundary(offerStart)}");
        Assert.Equal(new AnalyticsWaitlist(4, 0, 0, 0), beforeOffers.Waitlist);
        Assert.Null(beforeOffers.OfferClaimConversionRate);
        Assert.Equal(originalHold.CreatedAt, beforeOffers.Deal?.FirstSoldOutAt);

        var offersOnly = await ReadAnalyticsAsync(manager, DealAnalyticsPath(deal) +
            $"?from={UtcBoundary(offerStart)}&to={UtcBoundary(reservation.CreatedAt)}");
        Assert.Equal(new AnalyticsWaitlist(0, 4, 1, 2), offersOnly.Waitlist);
        Assert.Equal(25m, offersOnly.OfferClaimConversionRate);
        Assert.Equal(0, offersOnly.TotalReservations);
    }

    [Fact]
    public async Task AnalyticsOmitsUnreliableSellOutAndObservesCommittedPaymentAndInventoryTogether()
    {
        var owner = await AccountAsync("manager", BusinessRoles.DealManager);
        var customer = await AccountAsync("customer", BusinessRoles.Customer);
        var zero = await DealAsync(owner.Id, 0);
        var deal = await DealAsync(owner.Id, 1);
        using var staff = await SignInAsync(owner.Email);
        using var buyer = await SignInAsync(customer.Email);
        Assert.Null((await ReadAnalyticsAsync(staff, DealAnalyticsPath(zero))).Deal?.FirstSoldOutAt);

        var hold = await HoldForAnalyticsAsync(buyer, deal, 1, "hold");
        var providerEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var approve = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        PaymentProvider.Respond = async (payment, token) =>
        {
            providerEntered.SetResult();
            await approve.Task.WaitAsync(token);
            return PaymentProvider.Record(payment.Key, "Approved");
        };
        var payment = PayAsync(buyer, hold.Id, ApprovedCard, "payment");
        try
        {
            await providerEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var inFlight = await ReadAnalyticsAsync(staff, DealAnalyticsPath(deal));
            Assert.Equal(new AnalyticsPayments(0, 0, 1), inFlight.Payments);
            Assert.Equal(new AnalyticsInventory(1, 0, 1, 0), inFlight.Inventory);
            Assert.Equal(0, inFlight.ConfirmedOrders);
            var snapshots = Enumerable.Range(0, 12).Select(_ => ReadAnalyticsAsync(staff, DealAnalyticsPath(deal))).ToArray();
            approve.TrySetResult();
            using var completed = await payment;
            await BodyAsync<PaymentDto>(completed, 200);
            foreach (var snapshot in await Task.WhenAll(snapshots))
            {
                Assert.Equal(snapshot.ConfirmedOrders, snapshot.Inventory?.SoldStock);
                Assert.Equal(snapshot.ConfirmedOrders, snapshot.Payments.Approved);
                Assert.Equal(1 - snapshot.ConfirmedOrders, snapshot.Payments.Pending);
            }
        }
        finally
        {
            approve.TrySetResult();
        }

        var completedReport = await ReadAnalyticsAsync(staff, DealAnalyticsPath(deal));
        Assert.Equal(1, completedReport.ConfirmedOrders);
        Assert.NotNull(completedReport.Deal?.FirstSoldOutAt);
        await using var disposable = _postgres.CreateMigrationContext();
        await disposable.Database.ExecuteSqlAsync($"DELETE FROM public.stock_ledger WHERE deal_id = {deal}");
        Assert.Null((await ReadAnalyticsAsync(staff, DealAnalyticsPath(deal))).Deal?.FirstSoldOutAt);
    }

    private static string DealAnalyticsPath(Guid deal) => $"/api/v1/staff/deals/{deal}/analytics";

    private static string UtcBoundary(DateTimeOffset time) =>
        time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture);

    private static (string Currency, decimal Revenue, long Count) Sale(AnalyticsSales sale) =>
        (sale.Currency, decimal.Parse(sale.Revenue, CultureInfo.InvariantCulture), sale.ConfirmedOrders);

    private static async Task<ReservationDto> HoldForAnalyticsAsync(TestBrowser buyer, Guid deal, int count, string key)
    {
        using var response = await ReserveAsync(buyer, deal, count, key);
        var receipt = await BodyAsync<HoldReceipt>(response, 201);
        using var detail = await buyer.GetAsync($"/api/v1/reservations/{receipt.Id}");
        return await BodyAsync<ReservationDto>(detail, 200);
    }

    private static async Task<AnalyticsReport> ReadAnalyticsAsync(TestBrowser staff, string path)
    {
        using var response = await staff.GetAsync(path);
        return await BodyAsync<AnalyticsReport>(response, (int)HttpStatusCode.OK);
    }
}
