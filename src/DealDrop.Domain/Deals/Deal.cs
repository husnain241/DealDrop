using System.Diagnostics.CodeAnalysis;
using System.Text;
using DealDrop.Domain.Common;

namespace DealDrop.Domain.Deals;

public sealed class Deal
{
    private const int MaximumTitleLength = 200;

    private Deal(
        Guid id,
        Guid createdByUserId,
        string title,
        string description,
        string imageUrl,
        decimal originalPrice,
        decimal dealPrice,
        string currency,
        DateTimeOffset goLiveAt,
        DateTimeOffset endAt,
        int customerLimit,
        int holdDurationSeconds,
        DateTimeOffset createdAt)
    {
        Id = DomainValidation.Id(id, nameof(id));
        CreatedByUserId = DomainValidation.Id(createdByUserId, nameof(createdByUserId));
        SetDetails(title, description, imageUrl, originalPrice, dealPrice, currency,
            goLiveAt, endAt, customerLimit, holdDurationSeconds);
        Status = DealStatus.Draft;
        CreatedAt = DomainValidation.Utc(createdAt);
        UpdatedAt = CreatedAt;
    }

    public Guid Id { get; }
    public Guid CreatedByUserId { get; }
    public string Title { get; private set; }
    public string Description { get; private set; }
    public string ImageUrl { get; private set; }
    public decimal OriginalPrice { get; private set; }
    public decimal DealPrice { get; private set; }
    public string Currency { get; private set; }
    public DateTimeOffset GoLiveAt { get; private set; }
    public DateTimeOffset EndAt { get; private set; }
    public int CustomerLimit { get; private set; }
    public int HoldDurationSeconds { get; private set; }
    public DealStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public static Deal Create(
        Guid id,
        Guid createdByUserId,
        string title,
        string description,
        string imageUrl,
        decimal originalPrice,
        decimal dealPrice,
        string currency,
        DateTimeOffset goLiveAt,
        DateTimeOffset endAt,
        int customerLimit,
        int holdDurationSeconds,
        DateTimeOffset now) =>
        new(id, createdByUserId, title, description, imageUrl, originalPrice, dealPrice, currency,
            goLiveAt, endAt, customerLimit, holdDurationSeconds, now);

    public void UpdateDraft(
        string title,
        string description,
        string imageUrl,
        decimal originalPrice,
        decimal dealPrice,
        string currency,
        DateTimeOffset goLiveAt,
        DateTimeOffset endAt,
        int customerLimit,
        int holdDurationSeconds,
        DateTimeOffset now)
    {
        if (Status != DealStatus.Draft)
        {
            throw new DomainRuleException("Only draft deals can be updated.");
        }

        var updatedAt = DomainValidation.EventTime(now, UpdatedAt, nameof(now));
        SetDetails(title, description, imageUrl, originalPrice, dealPrice, currency,
            goLiveAt, endAt, customerLimit, holdDurationSeconds);
        UpdatedAt = updatedAt;
    }

    public void Schedule(DateTimeOffset now)
    {
        if (Status != DealStatus.Draft)
        {
            throw new DomainRuleException("Only draft deals can be scheduled.");
        }

        var scheduledAt = DomainValidation.EventTime(now, UpdatedAt, nameof(now));
        if (scheduledAt >= GoLiveAt)
        {
            throw new DomainRuleException("A scheduled deal must have a future go-live time.");
        }

        Status = DealStatus.Scheduled;
        UpdatedAt = scheduledAt;
    }

    public bool RefreshStatus(int availableStock, DateTimeOffset now)
    {
        var observedAt = DomainValidation.EventTime(now, UpdatedAt, nameof(now));
        var nextStatus = StatusAt(availableStock, observedAt);

        if (nextStatus == Status)
        {
            return false;
        }

        Status = nextStatus;
        UpdatedAt = observedAt;
        return true;
    }

    public DealStatus StatusAt(int availableStock, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(availableStock);
        return Status switch
        {
            DealStatus.Draft or DealStatus.Ended => Status,
            _ when now >= EndAt => DealStatus.Ended,
            DealStatus.Scheduled when now < GoLiveAt => Status,
            _ => availableStock == 0 ? DealStatus.SoldOut : DealStatus.Live
        };
    }

    [MemberNotNull(nameof(Title), nameof(Description), nameof(ImageUrl), nameof(Currency))]
    private void SetDetails(
        string title,
        string description,
        string imageUrl,
        decimal originalPrice,
        decimal dealPrice,
        string currency,
        DateTimeOffset goLiveAt,
        DateTimeOffset endAt,
        int customerLimit,
        int holdDurationSeconds)
    {
        var validTitle = DomainValidation.Text(title, nameof(title));
        var validDescription = DomainValidation.Text(description, nameof(description));
        var validImageUrl = DomainValidation.Text(imageUrl, nameof(imageUrl));
        DomainValidation.Money(originalPrice, nameof(originalPrice));
        DomainValidation.Money(dealPrice, nameof(dealPrice));
        var validCurrency = DomainValidation.Currency(currency, nameof(currency));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(customerLimit);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(holdDurationSeconds);

        if (validTitle.EnumerateRunes().Count() > MaximumTitleLength)
        {
            throw new ArgumentException("The deal title cannot exceed 200 characters.", nameof(title));
        }

        if (dealPrice >= originalPrice)
        {
            throw new ArgumentOutOfRangeException(nameof(dealPrice), "The deal price must be lower than the original price.");
        }

        if (endAt <= goLiveAt)
        {
            throw new ArgumentOutOfRangeException(nameof(endAt), "The end time must be after the go-live time.");
        }

        Title = validTitle;
        Description = validDescription;
        ImageUrl = validImageUrl;
        OriginalPrice = originalPrice;
        DealPrice = dealPrice;
        Currency = validCurrency;
        GoLiveAt = DomainValidation.Utc(goLiveAt);
        EndAt = DomainValidation.Utc(endAt);
        CustomerLimit = customerLimit;
        HoldDurationSeconds = holdDurationSeconds;
    }
}
