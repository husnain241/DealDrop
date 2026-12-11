using System.Net;
using DealDrop.Application.Accounts;
using DealDrop.Application.Deals;
using DealDrop.Application.Payments;
using DealDrop.Application.Reservations;
using DealDrop.Application.Waitlist;
using DealDrop.Domain.Deals;
using DealDrop.Domain.Inventory;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DealDrop.IntegrationTests;

public sealed partial class ReservationApiTests
{
    private const string Waitlist = "/api/v1/waitlist";

    [Fact]
    public async Task WaitlistJoinIsIdempotentAndTerminalEntriesCanRejoinAtTheBack()
    {
        var manager = await AccountAsync("manager", BusinessRoles.DealManager);
        var customer = await AccountAsync("customer", BusinessRoles.Customer);
        var other = await AccountAsync("other", BusinessRoles.Customer);
        var deal = await DealAsync(manager.Id, 0);
        var secondDeal = await DealAsync(manager.Id, 0);
        var availableDeal = await DealAsync(manager.Id, 1);
        using var browser = await SignInAsync(customer.Email);
        using var otherBrowser = await SignInAsync(other.Email);

        using var notJoined = await browser.GetAsync(DealWaitlistPath(deal));
        await ProblemAsync(notJoined, 404, "RESOURCE_NOT_FOUND");
        using var noKey = await browser.SendAsync(HttpMethod.Post, DealWaitlistPath(deal));
        await ProblemAsync(noKey, 400, "VALIDATION_FAILED");
        using var available = await browser.SendAsync(HttpMethod.Post, DealWaitlistPath(availableDeal), idempotencyKey: "join");
        Assert.Equal(HttpStatusCode.Conflict, available.StatusCode);

        var before = await NowAsync();
        var submissions = await Task.WhenAll(
            browser.SendAsync(HttpMethod.Post, DealWaitlistPath(deal), idempotencyKey: "join"),
            browser.SendAsync(HttpMethod.Post, DealWaitlistPath(deal), idempotencyKey: "join"));
        using var first = submissions[0];
        using var replay = submissions[1];
        var entry = await BodyAsync<WaitlistEntryDto>(first, 201);
        Assert.Equal(entry, await BodyAsync<WaitlistEntryDto>(replay, 201));
        Assert.Equal(deal, entry.DealId);
        Assert.Equal("Waiting", entry.Status);
        Assert.Equal(1, entry.QueuePosition);
        Assert.InRange(entry.CreatedAt, before, await NowAsync());

        using var otherKey = await browser.SendAsync(HttpMethod.Post, DealWaitlistPath(deal), idempotencyKey: "another-key");
        Assert.Equal(entry.Id, (await BodyAsync<WaitlistEntryDto>(otherKey, 200)).Id);
        using var mismatch = await browser.SendAsync(HttpMethod.Post, DealWaitlistPath(secondDeal), idempotencyKey: "join");
        await ProblemAsync(mismatch, 409, "IDEMPOTENCY_CONFLICT");
        var otherEntry = await JoinWaitlistAsync(otherBrowser, deal, "other-join");
        Assert.Equal(2, otherEntry.QueuePosition);

        using var cancelled = await browser.SendAsync(HttpMethod.Delete, EntryWaitlistPath(entry.Id));
        Assert.Equal("Cancelled", (await BodyAsync<WaitlistEntryDto>(cancelled, 200)).Status);
        using var repeatedDelete = await browser.SendAsync(HttpMethod.Delete, EntryWaitlistPath(entry.Id));
        Assert.Equal("Cancelled", (await BodyAsync<WaitlistEntryDto>(repeatedDelete, 200)).Status);
        using var lostResponse = await browser.SendAsync(HttpMethod.Post, DealWaitlistPath(deal), idempotencyKey: "join");
        Assert.Equal(entry, await BodyAsync<WaitlistEntryDto>(lostResponse, 201));
        var rejoined = await JoinWaitlistAsync(browser, deal, "rejoin");
        Assert.NotEqual(entry.Id, rejoined.Id);
        Assert.Equal(2, rejoined.QueuePosition);
        Assert.Equal(1, (await ReadWaitlistAsync(otherBrowser, deal)).QueuePosition);
        Assert.Equal(rejoined.Id, (await ReadWaitlistAsync(browser, deal)).Id);
        using var all = await browser.GetAsync(Waitlist);
        var allEntries = await BodyAsync<ReservationPage<WaitlistEntryDto>>(all, 200);
        Assert.Equal(new[] { rejoined.Id, entry.Id }, allEntries.Items.Select(item => item.Id));
        Assert.Equal(new[] { "Waiting", "Cancelled" }, allEntries.Items.Select(item => item.Status));
        using var active = await browser.GetAsync($"{Waitlist}?activeOnly=true&page=1&pageSize=1");
        var activeEntries = await BodyAsync<ReservationPage<WaitlistEntryDto>>(active, 200);
        Assert.Equal(1, activeEntries.TotalCount);
        Assert.Equal(rejoined.Id, Assert.Single(activeEntries.Items).Id);
        await AssertInventoryAsync(deal, 0, 0, 0, 0);
    }

    [Fact]
    public async Task WaitlistConcurrentCustomersReceiveDistinctPositionsInDatabaseJoinOrder()
    {
        var manager = await AccountAsync("manager", BusinessRoles.DealManager);
        var deal = await DealAsync(manager.Id, 0);
        var first = await AccountAsync("first", BusinessRoles.Customer);
        var second = await AccountAsync("second", BusinessRoles.Customer);
        var third = await AccountAsync("third", BusinessRoles.Customer);
        using var firstBrowser = await SignInAsync(first.Email);
        using var secondBrowser = await SignInAsync(second.Email);
        using var thirdBrowser = await SignInAsync(third.Email);
        var browsers = new[] { firstBrowser, secondBrowser, thirdBrowser };

        var submitted = await Task.WhenAll(browsers.Select(browser => JoinWaitlistAsync(browser, deal, "join")));
        var entries = await Task.WhenAll(browsers.Select(browser => ReadWaitlistAsync(browser, deal)));
        Assert.Equal(submitted.Select(item => item.Id), entries.Select(item => item.Id));
        Assert.Equal(3, entries.Select(item => item.Id).Distinct().Count());
        await using var db = _postgres.CreateRuntimeContext();
        var fifo = await db.Database.SqlQuery<Guid>($"""
            SELECT id AS "Value" FROM public.waitlist_entries WHERE deal_id = {deal} ORDER BY created_at, queue_sequence
            """).ToArrayAsync();
        Assert.Equal(fifo, entries.OrderBy(item => item.QueuePosition).Select(item => item.Id));
        Assert.Equal(new int?[] { 1, 2, 3 }, entries.OrderBy(item => item.QueuePosition).Select(item => item.QueuePosition));
    }

    [Fact]
    public async Task WaitlistAllocatesMultipleReleasedUnitsInFifoOrderAndPreventsReserveBypass()
    {
        var admin = await AccountAsync("admin", BusinessRoles.Admin);
        var first = await AccountAsync("first", BusinessRoles.Customer);
        var second = await AccountAsync("second", BusinessRoles.Customer);
        var third = await AccountAsync("third", BusinessRoles.Customer);
        var fourth = await AccountAsync("fourth", BusinessRoles.Customer);
        var outsider = await AccountAsync("outsider", BusinessRoles.Customer);
        var deal = await DealAsync(admin.Id, 0);
        using var staff = await SignInAsync(admin.Email);
        using var firstBrowser = await SignInAsync(first.Email);
        using var secondBrowser = await SignInAsync(second.Email);
        using var thirdBrowser = await SignInAsync(third.Email);
        using var fourthBrowser = await SignInAsync(fourth.Email);
        using var outsiderBrowser = await SignInAsync(outsider.Email);
        var firstEntry = await JoinWaitlistAsync(firstBrowser, deal, "first");
        var secondEntry = await JoinWaitlistAsync(secondBrowser, deal, "second");
        var thirdEntry = await JoinWaitlistAsync(thirdBrowser, deal, "third");
        await JoinWaitlistAsync(fourthBrowser, deal, "fourth");

        // Reproduce a timestamp tie while retaining the database-generated FIFO tie-breaker.
        await using (var fixture = _postgres.CreateMigrationContext())
        {
            await fixture.Database.ExecuteSqlAsync($"""
                UPDATE public.waitlist_entries SET created_at = {firstEntry.CreatedAt}
                WHERE id IN ({secondEntry.Id}, {thirdEntry.Id})
                """);
        }

        var adjust = staff.SendAsync(HttpMethod.Post, $"/api/v1/staff/deals/{deal}/stock-adjustments",
            new StockAdjustmentInput(2, "Two available units"));
        var reserve = ReserveAsync(outsiderBrowser, deal, 1, "try-reserve-at-release");
        var workers = Task.WhenAll(ProcessWaitlistAsync(), ProcessWaitlistAsync());
        using var adjusted = await adjust;
        using var attempted = await reserve;
        await workers;
        Assert.Equal(HttpStatusCode.OK, adjusted.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, attempted.StatusCode);
        Assert.Equal("Offered", (await ReadWaitlistAsync(firstBrowser, deal)).Status);
        Assert.Equal("Offered", (await ReadWaitlistAsync(secondBrowser, deal)).Status);
        Assert.Equal(1, (await ReadWaitlistAsync(thirdBrowser, deal)).QueuePosition);
        using var active = await firstBrowser.GetAsync($"{Waitlist}/offers");
        Assert.Equal(1, (await BodyAsync<ActiveWaitlistOffers>(active, 200)).Count);
        using var retry = await ReserveAsync(outsiderBrowser, deal, 1, "try-reserve-at-release");
        Assert.Equal(HttpStatusCode.Conflict, retry.StatusCode);
        await AssertInventoryAsync(deal, 2, 0, 2, 0);
        await AssertWaitlistReconciliationAsync(staff, deal, new StockBalances(2, 0, 2, 0));
        await AssertWaitlistMovementsAsync(deal, offered: 2, released: 0, claimed: 0);

        await ReachOfferDeadlineAsync(firstEntry.Id);
        await ReachOfferDeadlineAsync(secondEntry.Id);
        await Task.WhenAll(ProcessWaitlistAsync(), ProcessWaitlistAsync());
        Assert.Equal("Expired", (await ReadWaitlistAsync(firstBrowser, deal)).Status);
        Assert.Equal("Expired", (await ReadWaitlistAsync(secondBrowser, deal)).Status);
        Assert.Equal("Offered", (await ReadWaitlistAsync(thirdBrowser, deal)).Status);
        Assert.Equal("Offered", (await ReadWaitlistAsync(fourthBrowser, deal)).Status);
        await AssertInventoryAsync(deal, 2, 0, 2, 0);
        await AssertWaitlistMovementsAsync(deal, offered: 4, released: 2, claimed: 0);
    }

    [Fact]
    public async Task WaitlistClaimTransfersTheHoldOnceAndKeepsTheReservationDeadlineOnRetry()
    {
        var manager = await AccountAsync("manager", BusinessRoles.DealManager);
        var customer = await AccountAsync("customer", BusinessRoles.Customer);
        var deal = await DealAsync(manager.Id, 0, holdDurationSeconds: 420);
        var admin = await AccountAsync("admin", BusinessRoles.Admin);
        using var browser = await SignInAsync(customer.Email);
        using var staff = await SignInAsync(admin.Email);
        var entry = await JoinWaitlistAsync(browser, deal, "join");
        await AddWaitlistStockAsync(staff, deal);
        var offer = await ReadWaitlistAsync(browser, deal);
        Assert.Equal(TimeSpan.FromMinutes(5), offer.OfferExpiresAt - offer.OfferedAt);
        await AssertWaitlistReconciliationAsync(staff, deal, new StockBalances(1, 0, 1, 0));

        var claims = await Task.WhenAll(
            browser.SendAsync(HttpMethod.Post, ClaimWaitlistPath(entry.Id)),
            browser.SendAsync(HttpMethod.Post, ClaimWaitlistPath(entry.Id)));
        using var first = claims[0];
        using var duplicate = claims[1];
        var reservation = await BodyAsync<ReservationDto>(first, 200);
        Assert.Equal(reservation, await BodyAsync<ReservationDto>(duplicate, 200));
        Assert.Equal("Held", reservation.Status);
        Assert.Equal(1, reservation.Quantity);
        Assert.Equal(customer.Id, reservation.CustomerId);
        Assert.Equal(TimeSpan.FromMinutes(7), reservation.ExpiresAt - reservation.CreatedAt);
        var claimed = await ReadWaitlistAsync(browser, deal);
        Assert.Equal("Claimed", claimed.Status);
        Assert.Equal(reservation.Id, claimed.ReservationId);
        using var active = await browser.GetAsync($"{Waitlist}/offers");
        Assert.Equal(0, (await BodyAsync<ActiveWaitlistOffers>(active, 200)).Count);
        await AssertWaitlistReconciliationAsync(staff, deal, new StockBalances(1, 0, 1, 0));
        await AssertInventoryAsync(deal, 1, 0, 1, 0);
        await AssertWaitlistMovementsAsync(deal, offered: 1, released: 0, claimed: 1);

        await using var db = _postgres.CreateRuntimeContext();
        Assert.Equal(reservation.Id, (await db.Reservations.SingleAsync()).Id);
        Assert.Equal("Held", (await db.ReservationStatusHistories.SingleAsync()).NewStatus.ToString());
        Assert.Equal(DealStatus.SoldOut, (await db.Deals.SingleAsync()).Status);
        using var cancel = await browser.SendAsync(HttpMethod.Delete, EntryWaitlistPath(entry.Id));
        Assert.Equal(HttpStatusCode.Conflict, cancel.StatusCode);
        var rejoined = await JoinWaitlistAsync(browser, deal, "rejoin-after-claim");
        Assert.NotEqual(entry.Id, rejoined.Id);
    }

    [Fact]
    public async Task WaitlistExpiryAfterTheDealLockBeatsClaimAndFreshWorkersRecoverTheNextOffer()
    {
        var admin = await AccountAsync("admin", BusinessRoles.Admin);
        var first = await AccountAsync("first", BusinessRoles.Customer);
        var second = await AccountAsync("second", BusinessRoles.Customer);
        var third = await AccountAsync("third", BusinessRoles.Customer);
        var deal = await DealAsync(admin.Id, 0);
        using var staff = await SignInAsync(admin.Email);
        using var firstBrowser = await SignInAsync(first.Email);
        using var secondBrowser = await SignInAsync(second.Email);
        using var thirdBrowser = await SignInAsync(third.Email);
        var entry = await JoinWaitlistAsync(firstBrowser, deal, "first");
        var next = await JoinWaitlistAsync(secondBrowser, deal, "second");
        await JoinWaitlistAsync(thirdBrowser, deal, "third");
        await AddWaitlistStockAsync(staff, deal);

        await using var holder = _postgres.CreateRuntimeContext();
        await using var observer = _postgres.CreateRuntimeContext();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using (var transaction = await holder.Database.BeginTransactionAsync(timeout.Token))
        {
            await holder.Deals.FromSql($"SELECT * FROM public.deals WHERE id = {deal} FOR UPDATE").SingleAsync(timeout.Token);
            var claim = firstBrowser.SendAsync(HttpMethod.Post, ClaimWaitlistPath(entry.Id));
            while (!await observer.Database.SqlQuery<bool>($"""
                SELECT EXISTS (
                    SELECT 1 FROM pg_stat_activity
                    WHERE pid <> pg_backend_pid() AND wait_event_type = 'Lock'
                      AND query LIKE '%public.deals%' AND query LIKE '%FOR UPDATE%'
                ) AS "Value"
                """).SingleAsync(timeout.Token))
            {
                Assert.False(claim.IsCompleted, "The claim completed before acquiring the deal lock.");
                await Task.Delay(10, timeout.Token);
            }

            await holder.Database.ExecuteSqlAsync($"""
                UPDATE public.waitlist_entries SET offer_expires_at = clock_timestamp() WHERE id = {entry.Id}
                """, timeout.Token);
            var worker = ProcessWaitlistAsync();
            await transaction.CommitAsync(timeout.Token);
            using var rejected = await claim.WaitAsync(timeout.Token);
            Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
            await worker.WaitAsync(timeout.Token);
        }

        await ProcessWaitlistAsync();
        Assert.Equal("Expired", (await ReadWaitlistAsync(firstBrowser, deal)).Status);
        Assert.Equal("Offered", (await ReadWaitlistAsync(secondBrowser, deal)).Status);
        Assert.Equal(0, await observer.Reservations.CountAsync());
        await AssertInventoryAsync(deal, 1, 0, 1, 0);
        await AssertWaitlistMovementsAsync(deal, offered: 2, released: 1, claimed: 0);

        await ReachOfferDeadlineAsync(next.Id);
        using var due = await secondBrowser.GetAsync($"{Waitlist}/offers");
        Assert.Equal(0, (await BodyAsync<ActiveWaitlistOffers>(due, 200)).Count);
        // A fresh host resolves the processor without state from the previous host.
        await using var restarted = new AuthApiFactory(_postgres);
        await using var scope = restarted.Services.CreateAsyncScope();
        var processor = scope.ServiceProvider.GetRequiredService<IWaitlistProcessor>();
        await processor.ProcessDueAsync(100, CancellationToken.None);
        Assert.Equal("Expired", (await ReadWaitlistAsync(secondBrowser, deal)).Status);
        Assert.Equal("Offered", (await ReadWaitlistAsync(thirdBrowser, deal)).Status);
        await AssertInventoryAsync(deal, 1, 0, 1, 0);
        await AssertWaitlistMovementsAsync(deal, offered: 3, released: 2, claimed: 0);
    }

    [Fact]
    public async Task WaitlistOfferCancellationRacingClaimHasOnlyOneOutcome()
    {
        var admin = await AccountAsync("admin", BusinessRoles.Admin);
        var first = await AccountAsync("first", BusinessRoles.Customer);
        var second = await AccountAsync("second", BusinessRoles.Customer);
        var deal = await DealAsync(admin.Id, 0);
        using var staff = await SignInAsync(admin.Email);
        using var firstBrowser = await SignInAsync(first.Email);
        using var secondBrowser = await SignInAsync(second.Email);
        var entry = await JoinWaitlistAsync(firstBrowser, deal, "first");
        await JoinWaitlistAsync(secondBrowser, deal, "second");
        await AddWaitlistStockAsync(staff, deal);

        var submissions = await Task.WhenAll(
            firstBrowser.SendAsync(HttpMethod.Post, ClaimWaitlistPath(entry.Id)),
            firstBrowser.SendAsync(HttpMethod.Delete, EntryWaitlistPath(entry.Id)));
        using var claim = submissions[0];
        using var cancel = submissions[1];
        if (claim.StatusCode == HttpStatusCode.OK)
        {
            Assert.Equal(HttpStatusCode.Conflict, cancel.StatusCode);
            Assert.Equal("Claimed", (await ReadWaitlistAsync(firstBrowser, deal)).Status);
            Assert.Equal("Waiting", (await ReadWaitlistAsync(secondBrowser, deal)).Status);
            await AssertWaitlistMovementsAsync(deal, offered: 1, released: 0, claimed: 1);
        }
        else
        {
            Assert.Equal(HttpStatusCode.Conflict, claim.StatusCode);
            Assert.Equal("Cancelled", (await BodyAsync<WaitlistEntryDto>(cancel, 200)).Status);
            Assert.Equal("Offered", (await ReadWaitlistAsync(secondBrowser, deal)).Status);
            await AssertWaitlistMovementsAsync(deal, offered: 2, released: 1, claimed: 0);
        }
        await AssertInventoryAsync(deal, 1, 0, 1, 0);
    }

    [Fact]
    public async Task WaitlistDeclineReleasesTheOfferOnceAndPromotesTheNextCustomer()
    {
        var admin = await AccountAsync("admin", BusinessRoles.Admin);
        var first = await AccountAsync("first", BusinessRoles.Customer);
        var second = await AccountAsync("second", BusinessRoles.Customer);
        var deal = await DealAsync(admin.Id, 0);
        using var staff = await SignInAsync(admin.Email);
        using var firstBrowser = await SignInAsync(first.Email);
        using var secondBrowser = await SignInAsync(second.Email);
        var entry = await JoinWaitlistAsync(firstBrowser, deal, "first");
        await JoinWaitlistAsync(secondBrowser, deal, "second");
        await AddWaitlistStockAsync(staff, deal);

        using var decline = await firstBrowser.SendAsync(HttpMethod.Delete, EntryWaitlistPath(entry.Id));
        var cancelled = await BodyAsync<WaitlistEntryDto>(decline, 200);
        Assert.Equal("Cancelled", cancelled.Status);
        Assert.Equal("OfferDeclined", cancelled.Reason);
        using var replay = await firstBrowser.SendAsync(HttpMethod.Delete, EntryWaitlistPath(entry.Id));
        Assert.Equal(cancelled, await BodyAsync<WaitlistEntryDto>(replay, 200));
        Assert.Equal("Offered", (await ReadWaitlistAsync(secondBrowser, deal)).Status);
        await AssertInventoryAsync(deal, 1, 0, 1, 0);
        await AssertWaitlistMovementsAsync(deal, offered: 2, released: 1, claimed: 0);
    }

    [Fact]
    public async Task WaitlistOfferCountsTowardLimitAndIneligibleCustomersDoNotBlockTheQueue()
    {
        var admin = await AccountAsync("admin", BusinessRoles.Admin);
        var inactive = await AccountAsync("inactive", BusinessRoles.Customer);
        var first = await AccountAsync("first", BusinessRoles.Customer);
        var deal = await DealAsync(admin.Id, 1, customerLimit: 2);
        var exhausted = await DealAsync(admin.Id, 1, customerLimit: 1);
        using var staff = await SignInAsync(admin.Email);
        using var inactiveBrowser = await SignInAsync(inactive.Email);
        using var firstBrowser = await SignInAsync(first.Email);
        using var occupied = await ReserveAsync(firstBrowser, deal, 1, "held-one");
        await BodyAsync<HoldReceipt>(occupied, 201);
        using var full = await ReserveAsync(firstBrowser, exhausted, 1, "held-full");
        await BodyAsync<HoldReceipt>(full, 201);
        using var exhaustedJoin = await firstBrowser.SendAsync(HttpMethod.Post, DealWaitlistPath(exhausted),
            idempotencyKey: "over-limit");
        Assert.Equal(HttpStatusCode.Conflict, exhaustedJoin.StatusCode);

        var inactiveEntry = await JoinWaitlistAsync(inactiveBrowser, deal, "inactive");
        var firstEntry = await JoinWaitlistAsync(firstBrowser, deal, "first");
        using var deactivated = await staff.SendAsync(HttpMethod.Patch, $"/api/v1/users/{inactive.Id}/status",
            new { isActive = false });
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);
        using var revoked = await inactiveBrowser.GetAsync(Waitlist);
        await ProblemAsync(revoked, 401, "UNAUTHENTICATED");
        await AddWaitlistStockAsync(staff, deal, quantity: 2);
        Assert.Equal("Cancelled", await ReadStoredWaitlistStateAsync(inactiveEntry.Id));
        Assert.Equal("Offered", (await ReadWaitlistAsync(firstBrowser, deal)).Status);
        using var blocked = await ReserveAsync(firstBrowser, deal, 1, "over-limit-during-offer");
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        await AssertInventoryAsync(deal, 3, 1, 2, 0);
        using var claim = await firstBrowser.SendAsync(HttpMethod.Post, ClaimWaitlistPath(firstEntry.Id));
        Assert.Equal("Held", (await BodyAsync<ReservationDto>(claim, 200)).Status);
        await AssertInventoryAsync(deal, 3, 1, 2, 0);
    }

    [Fact]
    public async Task WaitlistSkipsACustomerWhoseLimitWasExhaustedBeforeAllocation()
    {
        var admin = await AccountAsync("admin", BusinessRoles.Admin);
        var first = await AccountAsync("first", BusinessRoles.Customer);
        var second = await AccountAsync("second", BusinessRoles.Customer);
        var deal = await DealAsync(admin.Id, 1, customerLimit: 2);
        using var staff = await SignInAsync(admin.Email);
        using var firstBrowser = await SignInAsync(first.Email);
        using var secondBrowser = await SignInAsync(second.Email);
        using var occupied = await ReserveAsync(firstBrowser, deal, 1, "held-one");
        await BodyAsync<HoldReceipt>(occupied, 201);
        await JoinWaitlistAsync(firstBrowser, deal, "first");
        await JoinWaitlistAsync(secondBrowser, deal, "second");

        await using var fixture = _postgres.CreateMigrationContext();
        await fixture.Database.ExecuteSqlAsync($"UPDATE public.deals SET customer_limit = 1 WHERE id = {deal}");

        await AddWaitlistStockAsync(staff, deal);
        var disqualified = await ReadWaitlistAsync(firstBrowser, deal);
        Assert.Equal("Cancelled", disqualified.Status);
        Assert.Equal("CustomerLimitReached", disqualified.Reason);
        Assert.Equal("Offered", (await ReadWaitlistAsync(secondBrowser, deal)).Status);
        await AssertInventoryAsync(deal, 2, 0, 2, 0);
    }

    [Fact]
    public async Task WaitlistDealEndReleasesOffersButPreservesExistingReservations()
    {
        var admin = await AccountAsync("admin", BusinessRoles.Admin);
        var first = await AccountAsync("first", BusinessRoles.Customer);
        var second = await AccountAsync("second", BusinessRoles.Customer);
        var deal = await DealAsync(admin.Id, 1, endMinutes: 2);
        using var staff = await SignInAsync(admin.Email);
        using var firstBrowser = await SignInAsync(first.Email);
        using var secondBrowser = await SignInAsync(second.Email);
        using var held = await ReserveAsync(secondBrowser, deal, 1, "hold");
        var hold = await BodyAsync<HoldReceipt>(held, 201);
        var entry = await JoinWaitlistAsync(firstBrowser, deal, "first");
        await JoinWaitlistAsync(secondBrowser, deal, "second");
        await AddWaitlistStockAsync(staff, deal);
        await using var db = _postgres.CreateRuntimeContext();
        var end = await db.Deals.Select(item => item.EndAt).SingleAsync();
        Assert.Equal(end, (await ReadWaitlistAsync(firstBrowser, deal)).OfferExpiresAt);
        await db.Database.ExecuteSqlAsync($"UPDATE public.deals SET end_at = clock_timestamp() WHERE id = {deal}");

        using var rejected = await firstBrowser.SendAsync(HttpMethod.Post, ClaimWaitlistPath(entry.Id));
        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
        await ProcessWaitlistAsync();
        Assert.Contains(await ReadStoredWaitlistStateAsync(entry.Id), new[] { "Expired", "Cancelled" });
        Assert.Equal("Cancelled", (await ReadWaitlistAsync(secondBrowser, deal)).Status);
        Assert.Equal("Held", (await db.Reservations.SingleAsync(item => item.Id == hold.Id)).Status.ToString());
        using var joinEnded = await firstBrowser.SendAsync(HttpMethod.Post, DealWaitlistPath(deal), idempotencyKey: "after-end");
        Assert.Equal(HttpStatusCode.Conflict, joinEnded.StatusCode);
        await AssertInventoryAsync(deal, 2, 1, 1, 0);
        await AssertWaitlistMovementsAsync(deal, offered: 1, released: 1, claimed: 0);
    }

    [Fact]
    public async Task WaitlistWaitsForDefinitivePaymentDeclineBeforeOfferingAReleasedUnit()
    {
        var admin = await AccountAsync("admin", BusinessRoles.Admin);
        var payer = await AccountAsync("payer", BusinessRoles.Customer);
        var waiting = await AccountAsync("waiting", BusinessRoles.Customer);
        var deal = await DealAsync(admin.Id, 1);
        using var paymentBrowser = await SignInAsync(payer.Email);
        using var waitingBrowser = await SignInAsync(waiting.Email);
        using var held = await ReserveAsync(paymentBrowser, deal, 1, "hold");
        var hold = await BodyAsync<HoldReceipt>(held, 201);
        await JoinWaitlistAsync(waitingBrowser, deal, "waiting");
        PaymentProvider.Respond = (_, _) => Task.FromResult<ChargeResult?>(null);
        using var submitted = await PayAsync(paymentBrowser, hold.Id, TimeoutCard, "payment");
        Assert.Equal(HttpStatusCode.Accepted, submitted.StatusCode);
        await ReachHoldDeadlineAsync(hold.Id);
        Assert.Equal(0, await ExpireAsync(100));
        await ProcessWaitlistAsync();
        Assert.Equal("Waiting", (await ReadWaitlistAsync(waitingBrowser, deal)).Status);
        await AssertInventoryAsync(deal, 1, 0, 1, 0);

        PaymentProvider.Record(Assert.Single(PaymentProvider.Submissions).Key, "Declined");
        await MakePaymentDueAsync();
        Assert.Equal(1, await ReconcileAsync());
        Assert.Equal("Offered", (await ReadWaitlistAsync(waitingBrowser, deal)).Status);
        await AssertInventoryAsync(deal, 1, 0, 1, 0);
        await AssertWaitlistMovementsAsync(deal, offered: 1, released: 0, claimed: 0);
    }

    [Fact]
    public async Task WaitlistAuthorizationUsesCustomerOwnershipStaffScopeAndCsrf()
    {
        var owner = await AccountAsync("owner", BusinessRoles.DealManager);
        var foreignManager = await AccountAsync("foreign-manager", BusinessRoles.DealManager);
        var admin = await AccountAsync("admin", BusinessRoles.Admin);
        var customer = await AccountAsync("customer", BusinessRoles.Customer);
        var other = await AccountAsync("other", BusinessRoles.Customer);
        var deal = await DealAsync(owner.Id, 0);
        using var ownerBrowser = await SignInAsync(owner.Email);
        using var foreignStaff = await SignInAsync(foreignManager.Email);
        using var adminBrowser = await SignInAsync(admin.Email);
        using var browser = await SignInAsync(customer.Email);
        using var otherBrowser = await SignInAsync(other.Email);
        using var anonymous = _api.CreateBrowser();

        using var unsigned = await anonymous.GetAsync(Waitlist);
        await ProblemAsync(unsigned, 401, "UNAUTHENTICATED");
        using var missingCsrf = await browser.SendAsync(HttpMethod.Post, DealWaitlistPath(deal),
            useCsrf: false, idempotencyKey: "join");
        await ProblemAsync(missingCsrf, 400, "CSRF_VALIDATION_FAILED");
        var entry = await JoinWaitlistAsync(browser, deal, "join");
        await JoinWaitlistAsync(otherBrowser, deal, "other-join");
        await AddWaitlistStockAsync(adminBrowser, deal);

        using var forgedClaim = await otherBrowser.SendAsync(HttpMethod.Post, ClaimWaitlistPath(entry.Id));
        await ProblemAsync(forgedClaim, 404, "RESOURCE_NOT_FOUND");
        using var forgedDelete = await otherBrowser.SendAsync(HttpMethod.Delete, EntryWaitlistPath(entry.Id));
        await ProblemAsync(forgedDelete, 404, "RESOURCE_NOT_FOUND");
        using var noClaimCsrf = await browser.SendAsync(HttpMethod.Post, ClaimWaitlistPath(entry.Id), useCsrf: false);
        await ProblemAsync(noClaimCsrf, 400, "CSRF_VALIDATION_FAILED");
        using var noCancelCsrf = await browser.SendAsync(HttpMethod.Delete, EntryWaitlistPath(entry.Id), useCsrf: false);
        await ProblemAsync(noCancelCsrf, 400, "CSRF_VALIDATION_FAILED");
        using var staffClaim = await ownerBrowser.SendAsync(HttpMethod.Post, ClaimWaitlistPath(entry.Id));
        await ProblemAsync(staffClaim, 403, "FORBIDDEN");

        var staffPath = $"/api/v1/staff/deals/{deal}/waitlist?pageSize=1";
        using var customerStaff = await browser.GetAsync(staffPath);
        await ProblemAsync(customerStaff, 403, "FORBIDDEN");
        using var foreign = await foreignStaff.GetAsync(staffPath);
        await ProblemAsync(foreign, 404, "RESOURCE_NOT_FOUND");
        using var ownerRead = await ownerBrowser.GetAsync(staffPath);
        var ownerPage = await BodyAsync<ReservationPage<WaitlistEntryDto>>(ownerRead, 200);
        Assert.Equal(2, ownerPage.TotalCount);
        Assert.Equal(customer.Id, Assert.Single(ownerPage.Items).CustomerId);
        using var adminRead = await adminBrowser.GetAsync(staffPath);
        Assert.Equal(2, (await BodyAsync<ReservationPage<WaitlistEntryDto>>(adminRead, 200)).TotalCount);
        using var personal = await browser.GetAsync(Waitlist);
        var personalEntry = Assert.Single((await BodyAsync<ReservationPage<WaitlistEntryDto>>(personal, 200)).Items);
        Assert.Equal(entry.Id, personalEntry.Id);
        Assert.Equal("Offered", personalEntry.Status);
        Assert.Null(personalEntry.CustomerId);
        Assert.True(personal.Headers.CacheControl?.NoStore);
        Assert.DoesNotContain(other.Id.ToString(), await personal.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("WaitlistOffer")]
    [InlineData("WaitlistClaim")]
    public async Task WaitlistLedgerFailureRollsBackTheEntireTransaction(string movement)
    {
        var admin = await AccountAsync("admin", BusinessRoles.Admin);
        var customer = await AccountAsync("customer", BusinessRoles.Customer);
        var deal = await DealAsync(admin.Id, 0);
        using var staff = await SignInAsync(admin.Email);
        using var browser = await SignInAsync(customer.Email);
        var entry = await JoinWaitlistAsync(browser, deal, "first");
        var blockOffer = movement == "WaitlistOffer";
        if (!blockOffer)
        {
            await AddWaitlistStockAsync(staff, deal);
        }

        await using var fixture = _postgres.CreateMigrationContext();
        await fixture.Database.ExecuteSqlRawAsync(blockOffer
            ? "ALTER TABLE public.stock_ledger ADD CONSTRAINT ck_waitlist_test_rollback CHECK (movement_type <> 'WaitlistOffer') NOT VALID"
            : "ALTER TABLE public.stock_ledger ADD CONSTRAINT ck_waitlist_test_rollback CHECK (movement_type <> 'WaitlistClaim') NOT VALID");
        try
        {
            using var failure = blockOffer
                ? await staff.SendAsync(HttpMethod.Post, $"/api/v1/staff/deals/{deal}/stock-adjustments",
                    new StockAdjustmentInput(1, "Forced offer failure"))
                : await browser.SendAsync(HttpMethod.Post, ClaimWaitlistPath(entry.Id));
            Assert.Equal(HttpStatusCode.InternalServerError, failure.StatusCode);
            Assert.DoesNotContain("ck_waitlist_test_rollback", await failure.Content.ReadAsStringAsync());
            Assert.Equal(blockOffer ? "Waiting" : "Offered", await ReadStoredWaitlistStateAsync(entry.Id));
            await AssertInventoryAsync(deal, blockOffer ? 0 : 1, 0, blockOffer ? 0 : 1, 0);
            Assert.Equal(0, await fixture.Reservations.CountAsync());
            Assert.Equal(0, await fixture.ReservationStatusHistories.CountAsync());
        }
        finally
        {
            await fixture.Database.ExecuteSqlRawAsync("ALTER TABLE public.stock_ledger DROP CONSTRAINT ck_waitlist_test_rollback");
        }

        if (blockOffer)
        {
            await AddWaitlistStockAsync(staff, deal);
        }
        using var retried = await browser.SendAsync(HttpMethod.Post, ClaimWaitlistPath(entry.Id));
        Assert.Equal("Held", (await BodyAsync<ReservationDto>(retried, 200)).Status);
        await AssertWaitlistMovementsAsync(deal, offered: 1, released: 0, claimed: 1);
    }

    private static async Task<WaitlistEntryDto> JoinWaitlistAsync(TestBrowser browser, Guid deal, string key)
    {
        using var response = await browser.SendAsync(HttpMethod.Post, DealWaitlistPath(deal), idempotencyKey: key);
        return await BodyAsync<WaitlistEntryDto>(response, 201);
    }

    private static async Task<WaitlistEntryDto> ReadWaitlistAsync(TestBrowser browser, Guid deal)
    {
        using var response = await browser.GetAsync(DealWaitlistPath(deal));
        return await BodyAsync<WaitlistEntryDto>(response, 200);
    }

    private static async Task AddWaitlistStockAsync(TestBrowser staff, Guid deal, int quantity = 1)
    {
        using var response = await staff.SendAsync(HttpMethod.Post, $"/api/v1/staff/deals/{deal}/stock-adjustments",
            new StockAdjustmentInput(quantity, "Waitlist stock fixture"));
        await BodyAsync<StaffDealDto>(response, 200);
    }

    private async Task<int> ProcessWaitlistAsync(int size = 100)
    {
        await using var scope = _api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IWaitlistProcessor>().ProcessDueAsync(size, CancellationToken.None);
    }

    private async Task ReachOfferDeadlineAsync(Guid entryId)
    {
        await using var db = _postgres.CreateRuntimeContext();
        await db.Database.ExecuteSqlAsync($"""
            UPDATE public.waitlist_entries SET offer_expires_at = clock_timestamp() WHERE id = {entryId}
            """);
    }

    private async Task<string> ReadStoredWaitlistStateAsync(Guid entryId)
    {
        await using var db = _postgres.CreateRuntimeContext();
        return await db.Database.SqlQuery<string>($"""
            SELECT status AS "Value" FROM public.waitlist_entries WHERE id = {entryId}
            """).SingleAsync();
    }

    private static async Task AssertWaitlistReconciliationAsync(TestBrowser staff, Guid deal, StockBalances expected)
    {
        using var response = await staff.GetAsync(ReconciliationPath(deal));
        var report = await BodyAsync<InventoryReconciliationDto>(response, 200);
        Assert.True(report.IsConsistent, string.Join(" ", report.Discrepancies));
        Assert.Equal(expected, report.Actual);
        Assert.Equal(expected, report.Expected);
    }

    private async Task AssertWaitlistMovementsAsync(Guid dealId, int offered, int released, int claimed)
    {
        await using var db = _postgres.CreateRuntimeContext();
        var entries = await db.StockLedgerEntries.Where(item => item.DealId == dealId).ToListAsync();
        var offers = entries.Where(item => item.MovementType == StockMovementType.WaitlistOffer).ToArray();
        var releases = entries.Where(item => item.MovementType == StockMovementType.WaitlistRelease).ToArray();
        var claims = entries.Where(item => item.MovementType == StockMovementType.WaitlistClaim).ToArray();
        Assert.Equal((offered, released, claimed), (offers.Length, releases.Length, claims.Length));
        Assert.All(offers, item => Assert.Equal((0, -1, 1, 0), (item.TotalDelta, item.AvailableDelta, item.HeldDelta, item.SoldDelta)));
        Assert.All(releases, item => Assert.Equal((0, 1, -1, 0), (item.TotalDelta, item.AvailableDelta, item.HeldDelta, item.SoldDelta)));
        Assert.All(claims, item =>
        {
            Assert.NotNull(item.ReservationId);
            Assert.Equal((0, 0, 0, 0), (item.TotalDelta, item.AvailableDelta, item.HeldDelta, item.SoldDelta));
        });
    }

    private static string DealWaitlistPath(Guid dealId) => $"/api/v1/deals/{dealId}/waitlist";
    private static string EntryWaitlistPath(Guid entryId) => $"{Waitlist}/{entryId}";
    private static string ClaimWaitlistPath(Guid entryId) => $"{EntryWaitlistPath(entryId)}/claim";
}
