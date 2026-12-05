using DealDrop.Domain.Common;

namespace DealDrop.Domain.Reservations;

public sealed class Reservation
{
    private Reservation(
        Guid id,
        Guid dealId,
        Guid customerId,
        int quantity,
        decimal unitPrice,
        string currency,
        DateTimeOffset createdAt,
        DateTimeOffset expiresAt)
    {
        Id = id;
        DealId = dealId;
        CustomerId = customerId;
        Quantity = quantity;
        UnitPrice = unitPrice;
        Currency = currency;
        CreatedAt = createdAt;
        ExpiresAt = expiresAt;
        Status = ReservationStatus.Held;
        UpdatedAt = createdAt;
    }

    public Guid Id { get; }
    public Guid DealId { get; }
    public Guid CustomerId { get; }
    public int Quantity { get; }
    public decimal UnitPrice { get; }
    public decimal TotalAmount => Quantity * UnitPrice;
    public string Currency { get; }
    public ReservationStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset ExpiresAt { get; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? ConfirmedAt { get; private set; }
    public DateTimeOffset? CancelledAt { get; private set; }
    public DateTimeOffset? ExpiredAt { get; private set; }

    public static Reservation Create(
        Guid id,
        Guid dealId,
        Guid customerId,
        int quantity,
        decimal unitPrice,
        string currency,
        DateTimeOffset createdAt,
        DateTimeOffset expiresAt)
    {
        DomainValidation.Id(id, nameof(id));
        DomainValidation.Id(dealId, nameof(dealId));
        DomainValidation.Id(customerId, nameof(customerId));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        DomainValidation.Money(unitPrice, nameof(unitPrice));
        string validatedCurrency = DomainValidation.Currency(currency, nameof(currency));

        if (quantity * unitPrice > DomainValidation.MaxMoney)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), "The reservation total exceeds the supported monetary amount.");
        }

        if (expiresAt <= createdAt)
        {
            throw new ArgumentOutOfRangeException(nameof(expiresAt), "Expiry must be after creation.");
        }

        return new Reservation(
            id,
            dealId,
            customerId,
            quantity,
            unitPrice,
            validatedCurrency,
            DomainValidation.Utc(createdAt),
            DomainValidation.Utc(expiresAt));
    }

    public void ClaimPayment(DateTimeOffset now)
    {
        now = ValidateActiveHold(now);
        SetStatus(ReservationStatus.PaymentPending, now);
    }

    public void ConfirmPayment(DateTimeOffset now)
    {
        now = ValidateTransition(ReservationStatus.PaymentPending, now);
        SetStatus(ReservationStatus.Confirmed, now);
        ConfirmedAt = now;
    }

    public void DeclinePayment(DateTimeOffset now)
    {
        now = ValidateTransition(ReservationStatus.PaymentPending, now);
        if (now >= ExpiresAt)
        {
            SetStatus(ReservationStatus.Expired, now);
            ExpiredAt = now;
        }
        else
        {
            SetStatus(ReservationStatus.Held, now);
        }
    }

    public void Cancel(DateTimeOffset now)
    {
        now = ValidateActiveHold(now);
        SetStatus(ReservationStatus.Cancelled, now);
        CancelledAt = now;
    }

    public void Expire(DateTimeOffset now)
    {
        now = ValidateTransition(ReservationStatus.Held, now);
        if (now < ExpiresAt)
        {
            throw new DomainRuleException("The reservation has not reached its expiry time.");
        }

        SetStatus(ReservationStatus.Expired, now);
        ExpiredAt = now;
    }

    private DateTimeOffset ValidateActiveHold(DateTimeOffset now)
    {
        now = ValidateTransition(ReservationStatus.Held, now);
        if (now >= ExpiresAt)
        {
            throw new DomainRuleException("The reservation hold has expired.");
        }

        return now;
    }

    private DateTimeOffset ValidateTransition(ReservationStatus expectedStatus, DateTimeOffset now)
    {
        if (Status != expectedStatus)
        {
            throw new DomainRuleException($"The reservation must be {expectedStatus}. Its current status is {Status}.");
        }

        return DomainValidation.EventTime(now, UpdatedAt, nameof(now));
    }

    private void SetStatus(ReservationStatus status, DateTimeOffset now)
    {
        Status = status;
        UpdatedAt = now;
    }
}
