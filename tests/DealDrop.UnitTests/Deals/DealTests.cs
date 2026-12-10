using DealDrop.Domain.Common;
using DealDrop.Domain.Deals;

namespace DealDrop.UnitTests.Deals;

public sealed class DealTests
{
    private static readonly Guid DealId = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid ManagerId = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset GoLiveAt = Now.AddHours(1);
    private static readonly DateTimeOffset EndAt = Now.AddHours(2);

    [Fact]
    public void CreateStoresDraftDetailsAndUtcTimestamps()
    {
        var deal = CreateDeal(goLiveAt: GoLiveAt.ToOffset(TimeSpan.FromHours(5)));

        Assert.Equal(DealId, deal.Id);
        Assert.Equal(ManagerId, deal.CreatedByUserId);
        Assert.Equal("Deal title", deal.Title);
        Assert.Equal("Deal description", deal.Description);
        Assert.Equal("https://example.test/image.png", deal.ImageUrl);
        Assert.Equal(20m, deal.OriginalPrice);
        Assert.Equal(10m, deal.DealPrice);
        Assert.Equal("USD", deal.Currency);
        Assert.Equal(GoLiveAt, deal.GoLiveAt);
        Assert.Equal(TimeSpan.Zero, deal.GoLiveAt.Offset);
        Assert.Equal(EndAt, deal.EndAt);
        Assert.Equal(2, deal.CustomerLimit);
        Assert.Equal(300, deal.HoldDurationSeconds);
        Assert.Equal(DealStatus.Draft, deal.Status);
        Assert.Equal(Now, deal.CreatedAt);
        Assert.Equal(deal.CreatedAt, deal.UpdatedAt);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-1, 1)]
    [InlineData(20, 0)]
    [InlineData(20, -1)]
    [InlineData(20, 20)]
    [InlineData(20, 21)]
    public void CreateRejectsInvalidPrices(int originalPrice, int dealPrice)
    {
        Assert.ThrowsAny<ArgumentException>(() => CreateDeal(originalPrice: originalPrice, dealPrice: dealPrice));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void CreateRejectsEndTimeAtOrBeforeGoLive(int minutesAfterGoLive)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            CreateDeal(endAt: GoLiveAt.AddMinutes(minutesAfterGoLive)));
    }

    [Theory]
    [InlineData(0, 300)]
    [InlineData(-1, 300)]
    [InlineData(2, 0)]
    [InlineData(2, -1)]
    public void CreateRejectsInvalidCustomerLimitsAndHoldDurations(int customerLimit, int holdDurationSeconds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            CreateDeal(customerLimit: customerLimit, holdDurationSeconds: holdDurationSeconds));
    }

    [Theory]
    [InlineData("", "Description", "Image URL")]
    [InlineData("Title", " \t", "Image URL")]
    [InlineData("Title", "Description", "")]
    public void CreateRequiresTextFields(string title, string description, string imageUrl)
    {
        Assert.ThrowsAny<ArgumentException>(() => CreateDeal(title: title, description: description, imageUrl: imageUrl));
    }

    [Fact]
    public void CreateRejectsPriceWithSubCentPrecision()
    {
        Assert.ThrowsAny<ArgumentException>(() => CreateDeal(dealPrice: 10.001m));
    }

    [Fact]
    public void ScheduleMovesDraftWithFutureStartToScheduled()
    {
        var deal = CreateDeal();
        var scheduledAt = Now.AddMinutes(1);

        deal.Schedule(scheduledAt);

        Assert.Equal(DealStatus.Scheduled, deal.Status);
        Assert.Equal(scheduledAt, deal.UpdatedAt);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void ScheduleRejectsGoLiveAtOrBeforeSchedulingTime(int minutesAfterGoLive)
    {
        var deal = CreateDeal();

        Assert.Throws<DomainRuleException>(() => deal.Schedule(GoLiveAt.AddMinutes(minutesAfterGoLive)));
        Assert.Equal(DealStatus.Draft, deal.Status);
        Assert.Equal(Now, deal.UpdatedAt);
    }

    [Fact]
    public void RefreshDoesNotActivateDraftOrScheduledDealBeforeGoLive()
    {
        var deal = CreateDeal();

        Assert.False(deal.RefreshStatus(1, GoLiveAt));
        Assert.Equal(DealStatus.Draft, deal.Status);
        deal.Schedule(Now);

        Assert.False(deal.RefreshStatus(1, GoLiveAt.AddTicks(-1)));
        Assert.Equal(DealStatus.Scheduled, deal.Status);
        Assert.Equal(Now, deal.UpdatedAt);
    }

    [Theory]
    [InlineData(1, DealStatus.Live)]
    [InlineData(0, DealStatus.SoldOut)]
    public void RefreshActivatesDueDealBasedOnAvailableStock(int availableStock, DealStatus expected)
    {
        var deal = CreateScheduledDeal();

        Assert.True(deal.RefreshStatus(availableStock, GoLiveAt));

        Assert.Equal(expected, deal.Status);
        Assert.Equal(GoLiveAt, deal.UpdatedAt);
    }

    [Fact]
    public void RefreshMovesLiveDealToSoldOutAndReopensItBeforeEnd()
    {
        var deal = CreateScheduledDeal();
        deal.RefreshStatus(4, GoLiveAt);

        Assert.True(deal.RefreshStatus(0, GoLiveAt.AddMinutes(1)));
        Assert.Equal(DealStatus.SoldOut, deal.Status);
        Assert.True(deal.RefreshStatus(1, EndAt.AddTicks(-1)));
        Assert.Equal(DealStatus.Live, deal.Status);
    }

    [Fact]
    public void StatusAtProjectsExactBoundariesWithoutPersistingAChange()
    {
        var deal = CreateScheduledDeal();

        Assert.Equal(DealStatus.Scheduled, deal.StatusAt(1, GoLiveAt.AddTicks(-1)));
        Assert.Equal(DealStatus.Live, deal.StatusAt(1, GoLiveAt));
        Assert.Equal(DealStatus.SoldOut, deal.StatusAt(0, GoLiveAt));
        Assert.Equal(DealStatus.Ended, deal.StatusAt(1, EndAt));
        Assert.Equal(DealStatus.Scheduled, deal.Status);
        Assert.Equal(Now, deal.UpdatedAt);
    }

    [Theory]
    [InlineData(DealStatus.Scheduled)]
    [InlineData(DealStatus.Live)]
    [InlineData(DealStatus.SoldOut)]
    public void EndDeadlineTakesPriorityAndEndingIsTerminal(DealStatus statusBeforeEnding)
    {
        var deal = CreateScheduledDeal();
        if (statusBeforeEnding != DealStatus.Scheduled)
        {
            deal.RefreshStatus(statusBeforeEnding == DealStatus.Live ? 1 : 0, GoLiveAt);
        }

        Assert.True(deal.RefreshStatus(1, EndAt));
        Assert.Equal(DealStatus.Ended, deal.Status);
        Assert.False(deal.RefreshStatus(1, EndAt.AddHours(1)));
        Assert.Throws<DomainRuleException>(() => deal.Schedule(EndAt.AddHours(1)));
        Assert.Equal(DealStatus.Ended, deal.Status);
        Assert.Equal(EndAt, deal.UpdatedAt);
    }

    [Fact]
    public void DraftUpdateValidatesEverythingBeforeChangingDetails()
    {
        var deal = CreateDeal();
        var updatedAt = Now.AddMinutes(1);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            deal.UpdateDraft("New title", "New description", "New image", 30m, 15m, "USD", GoLiveAt,
                EndAt, 4, 0, updatedAt));
        Assert.Equal("Deal title", deal.Title);
        Assert.Equal(10m, deal.DealPrice);
        Assert.Equal(Now, deal.UpdatedAt);

        deal.UpdateDraft("New title", "New description", "New image", 30m, 15m, "USD", GoLiveAt,
            EndAt, 4, 600, updatedAt);

        Assert.Equal("New title", deal.Title);
        Assert.Equal("New description", deal.Description);
        Assert.Equal(15m, deal.DealPrice);
        Assert.Equal(4, deal.CustomerLimit);
        Assert.Equal(600, deal.HoldDurationSeconds);
        Assert.Equal(updatedAt, deal.UpdatedAt);
        Assert.Equal(DealStatus.Draft, deal.Status);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    public void UpdateRejectsEditsAfterActivationIncludingSoldOut(int stockAtActivation)
    {
        var deal = CreateScheduledDeal();
        deal.RefreshStatus(stockAtActivation, GoLiveAt);

        Assert.Throws<DomainRuleException>(() =>
            deal.UpdateDraft("New title", "New description", "New image", 30m, 15m, "USD", GoLiveAt,
                EndAt, 4, 600, GoLiveAt.AddMinutes(1)));
        Assert.Equal("Deal title", deal.Title);
        Assert.Equal(10m, deal.DealPrice);
        Assert.Equal(GoLiveAt, deal.UpdatedAt);
    }

    [Fact]
    public void ScheduledDealCannotBeRescheduledOrEdited()
    {
        var deal = CreateScheduledDeal();

        Assert.Throws<DomainRuleException>(() => deal.Schedule(Now.AddMinutes(1)));
        Assert.Throws<DomainRuleException>(() =>
            deal.UpdateDraft("New title", "New description", "New image", 30m, 15m, "USD", GoLiveAt,
                EndAt, 4, 600, Now.AddMinutes(1)));
        Assert.Equal(DealStatus.Scheduled, deal.Status);
        Assert.Equal(GoLiveAt, deal.GoLiveAt);
        Assert.Equal(Now, deal.UpdatedAt);
    }

    private static Deal CreateScheduledDeal()
    {
        var deal = CreateDeal();
        deal.Schedule(Now);
        return deal;
    }

    private static Deal CreateDeal(
        decimal originalPrice = 20m,
        decimal dealPrice = 10m,
        DateTimeOffset? goLiveAt = null,
        DateTimeOffset? endAt = null,
        int customerLimit = 2,
        int holdDurationSeconds = 300,
        string title = "Deal title",
        string description = "Deal description",
        string imageUrl = "https://example.test/image.png") =>
        Deal.Create(DealId, ManagerId, title, description, imageUrl, originalPrice, dealPrice, "USD",
            goLiveAt ?? GoLiveAt, endAt ?? EndAt, customerLimit, holdDurationSeconds, Now);
}
