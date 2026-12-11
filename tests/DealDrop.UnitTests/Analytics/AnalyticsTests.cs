using DealDrop.Application.Analytics;
using DealDrop.Application.Deals;

namespace DealDrop.UnitTests.Analytics;

public sealed class AnalyticsTests
{
    [Fact]
    public void FiltersUseUtcHalfOpenBoundaries()
    {
        var filter = AnalyticsFilter.Validate(new AnalyticsRequest
        {
            From = "2026-12-01T00:00:00Z", To = "2026-12-02T00:00:00.123456+00:00",
            Status = "SoldOut", TrendCurrency = "eur", Granularity = "week"
        }, null);
        Assert.Equal(TimeSpan.Zero, filter.From!.Value.Offset);
        Assert.Equal(123456, filter.To!.Value.Millisecond * 1000 + filter.To.Value.Microsecond);
        Assert.Equal(("SoldOut", "EUR", "week"), (filter.Status, filter.TrendCurrency, filter.Granularity));
    }

    [Theory]
    [InlineData("2026-12-01", "2026-12-02T00:00:00Z")]
    [InlineData("2026-12-01T00:00:00", "2026-12-02T00:00:00Z")]
    [InlineData("2026-12-01T00:00:00+05:00", "2026-12-02T00:00:00Z")]
    [InlineData("2026-12-01T00:00:00Z", null)]
    [InlineData("2026-12-01T00:00:00Z", "2026-12-01T00:00:00Z")]
    [InlineData("2026-12-01T00:00:00Z", "2028-01-01T00:00:00Z")]
    public void FiltersRejectInvalidRanges(string from, string? to)
    {
        Assert.Equal("VALIDATION_FAILED", Assert.Throws<DealException>(() => AnalyticsFilter.Validate(
            new AnalyticsRequest { From = from, To = to }, null)).Code);
    }

    [Fact]
    public void RatiosUseTheirOwnDenominatorsAndReturnNullForNoData()
    {
        var empty = new AnalyticsReport(DateTimeOffset.UnixEpoch, new(DateTimeOffset.UnixEpoch,
            DateTimeOffset.UnixEpoch.AddDays(1), "day"), null, [], [], new(0, 0, 4), new(0, 0, 0, 0), [], null, [], [],
            new(2, 0, 0, 0));
        Assert.Null(empty.ReservationConversionRate);
        Assert.Null(empty.ReservationExpirationRate);
        Assert.Null(empty.PaymentFailureRate);
        Assert.Null(empty.InventoryUtilization);
        Assert.Null(empty.OfferClaimConversionRate);

        var report = empty with
        {
            ReservationStatuses = [new("Confirmed", 2), new("Expired", 1), new("Cancelled", 2), new("PaymentPending", 1)],
            Payments = new(2, 1, 4), Inventory = new(10, 3, 2, 5), Waitlist = new(7, 3, 1, 1)
        };
        Assert.Equal(33.33m, report.ReservationConversionRate);
        Assert.Equal(16.67m, report.ReservationExpirationRate);
        Assert.Equal(33.33m, report.PaymentFailureRate);
        Assert.Equal(50m, report.InventoryUtilization);
        Assert.Equal(33.33m, report.OfferClaimConversionRate);
    }
}
