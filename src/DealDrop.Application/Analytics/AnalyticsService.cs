using System.Globalization;
using DealDrop.Application.Deals;
using DealDrop.Domain.Deals;

namespace DealDrop.Application.Analytics;

public sealed class AnalyticsRequest
{
    public string? From { get; init; }
    public string? To { get; init; }
    public Guid? DealId { get; init; }
    public string? Status { get; init; }
    public string? Granularity { get; init; }
    public string? TrendCurrency { get; init; }
}

public sealed record AnalyticsFilter(DateTimeOffset? From, DateTimeOffset? To, Guid? DealId,
    string? Status, string Granularity, string? TrendCurrency)
{
    public static AnalyticsFilter Validate(AnalyticsRequest request, Guid? routeDealId)
    {
        var from = ParseUtc(request.From);
        var to = ParseUtc(request.To);
        if (from.HasValue != to.HasValue ||
            (from is { } start && to is { } end &&
             (start < DateTimeOffset.UnixEpoch || end.Year >= 9999 || end <= start || end - start > TimeSpan.FromDays(366))))
        {
            throw DealException.Invalid("Provide both UTC boundaries for a positive range of at most 366 days from 1970 onward.");
        }

        var dealId = routeDealId ?? request.DealId;
        if (dealId == Guid.Empty || (routeDealId is not null && request.DealId is { } selected && selected != routeDealId))
        {
            throw DealException.Invalid("Provide a valid deal identifier that matches the requested resource.");
        }

        if (request.Status is { } status && (routeDealId is not null || !Enum.GetNames<DealStatus>().Contains(status)))
        {
            throw DealException.Invalid("Deal lifecycle status is an overview filter. Use Draft, Scheduled, Live, SoldOut or Ended.");
        }

        var granularity = request.Granularity ?? "day";
        if (granularity is not ("day" or "week"))
        {
            throw DealException.Invalid("Trend granularity must be day or week.");
        }

        var currency = request.TrendCurrency?.ToUpperInvariant();
        if (currency is not null && (currency.Length != 3 || currency.Any(character => character is < 'A' or > 'Z')))
        {
            throw DealException.Invalid("Trend currency must be a three-letter currency code.");
        }

        return new AnalyticsFilter(from, to, dealId, request.Status, granularity, currency);
    }

    private static DateTimeOffset? ParseUtc(string? value)
    {
        if (value is null)
            return null;

        string[] formats = ["yyyy-MM-dd'T'HH:mm:ss.FFFFFF'Z'", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFzzz"];
        if (!DateTimeOffset.TryParseExact(value, formats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal,
                out var utc) || utc.Offset != TimeSpan.Zero)
        {
            throw DealException.Invalid("Use ISO 8601 timestamps with a UTC offset, for example 2026-12-01T00:00:00Z.");
        }

        return utc;
    }
}

public sealed record AnalyticsDeal(Guid Id, string Title, string Status, DateTimeOffset GoLiveAt,
    DateTimeOffset? FirstSoldOutAt)
{
    public decimal? MinutesToFirstSellOut => FirstSoldOutAt is { } time
        ? (decimal)(time - GoLiveAt).Ticks / TimeSpan.TicksPerMinute
        : null;
}

public sealed record AnalyticsPeriod(DateTimeOffset From, DateTimeOffset To, string Granularity);
public sealed record AnalyticsCount(string Status, long Count);
public sealed record AnalyticsPayments(long Approved, long Declined, long Pending);
public sealed record AnalyticsWaitlist(long TotalEntries, long OffersIssued, long OffersClaimed, long OffersExpired);
public sealed record AnalyticsInventory(long TotalStock, long AvailableStock, long HeldStock, long SoldStock);
public sealed record AnalyticsSales(string Currency, string Revenue, long ConfirmedOrders);
public sealed record AnalyticsTrend(DateTimeOffset StartsAt, long Reservations, string? Revenue);
public sealed record AnalyticsRanking(Guid DealId, string DealTitle, long ConfirmedOrders,
    IReadOnlyList<AnalyticsSales> RevenueByCurrency);

public sealed record AnalyticsReport(
    DateTimeOffset ObservedAt, AnalyticsPeriod Period, AnalyticsDeal? Deal,
    IReadOnlyList<AnalyticsCount> DealStatuses, IReadOnlyList<AnalyticsCount> ReservationStatuses,
    AnalyticsPayments Payments, AnalyticsInventory? Inventory, IReadOnlyList<AnalyticsSales> RevenueByCurrency,
    string? TrendCurrency, IReadOnlyList<AnalyticsTrend> Trends, IReadOnlyList<AnalyticsRanking> TopDeals,
    AnalyticsWaitlist Waitlist)
{
    public long TotalDeals => DealStatuses.Sum(item => item.Count);
    public long TotalReservations => ReservationStatuses.Sum(item => item.Count);
    public long ConfirmedOrders => RevenueByCurrency.Sum(item => item.ConfirmedOrders);
    public decimal? ReservationConversionRate => ReservationRate("Confirmed");
    public decimal? ReservationExpirationRate => ReservationRate("Expired");
    public decimal? PaymentFailureRate => Percentage(Payments.Declined, Payments.Approved + Payments.Declined);
    public decimal? InventoryUtilization => Inventory is { } stock ? Percentage(stock.SoldStock, stock.TotalStock) : null;
    public decimal? OfferClaimConversionRate => Percentage(Waitlist.OffersClaimed, Waitlist.OffersIssued);

    private decimal? ReservationRate(string status) =>
        Percentage(ReservationStatuses.FirstOrDefault(item => item.Status == status)?.Count ?? 0, TotalReservations);

    private static decimal? Percentage(long numerator, long denominator) =>
        denominator == 0 ? null : decimal.Round(numerator * 100m / denominator, 2, MidpointRounding.AwayFromZero);
}

public interface IAnalyticsStore
{
    Task<AnalyticsReport> ReadAsync(AnalyticsFilter filter, DealActor actor, CancellationToken cancellationToken);
}

public sealed class AnalyticsService(IAnalyticsStore store)
{
    public async Task<AnalyticsReport> ReadAsync(AnalyticsRequest request, Guid? dealId, DealActor actor,
        CancellationToken cancellationToken)
    {
        var filter = AnalyticsFilter.Validate(request, dealId);
        var report = await store.ReadAsync(filter, actor, cancellationToken);
        return filter.DealId is not null && report.Deal is null ? throw DealException.Missing() : report;
    }
}
