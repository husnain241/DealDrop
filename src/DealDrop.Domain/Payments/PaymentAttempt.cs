using DealDrop.Domain.Common;

namespace DealDrop.Domain.Payments;

public sealed class PaymentAttempt
{
    private PaymentAttempt(
        Guid id,
        Guid reservationId,
        string providerKey,
        decimal amount,
        string currency,
        string? cardLastFour,
        string mockScenario,
        DateTimeOffset createdAt,
        DateTimeOffset? nextReconciliationAt)
    {
        Id = id;
        ReservationId = reservationId;
        ProviderKey = providerKey;
        Amount = amount;
        Currency = currency;
        Status = PaymentStatus.Pending;
        CardLastFour = cardLastFour;
        MockScenario = mockScenario;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
        NextReconciliationAt = nextReconciliationAt;
    }

    public Guid Id { get; }
    public Guid ReservationId { get; }
    public string ProviderKey { get; }
    public Guid? ProviderChargeId { get; private set; }
    public decimal Amount { get; }
    public string Currency { get; }
    public PaymentStatus Status { get; private set; }
    public string? CardLastFour { get; }
    public string MockScenario { get; }
    public string? FailureReason { get; private set; }
    public int ReconciliationAttempts { get; private set; }
    public DateTimeOffset? NextReconciliationAt { get; private set; }
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }

    public static PaymentAttempt Create(
        Guid id,
        Guid reservationId,
        string providerKey,
        decimal amount,
        string currency,
        string? cardLastFour,
        string mockScenario,
        DateTimeOffset createdAt,
        DateTimeOffset nextReconciliationAt)
    {
        if (cardLastFour is not null &&
            (cardLastFour.Length != 4 || !cardLastFour.All(char.IsAsciiDigit)))
        {
            throw new ArgumentException("Card last four must contain exactly four ASCII digits.", nameof(cardLastFour));
        }

        mockScenario = ValidatePaymentText(mockScenario, nameof(mockScenario));
        if (!char.IsAsciiLetter(mockScenario[0]) ||
            !mockScenario.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_'))
        {
            throw new ArgumentException("Mock scenario must be an identifier that starts with a letter.", nameof(mockScenario));
        }

        createdAt = DomainValidation.Utc(createdAt);
        return new PaymentAttempt(
            DomainValidation.Id(id, nameof(id)),
            DomainValidation.Id(reservationId, nameof(reservationId)),
            ValidateProviderKey(providerKey),
            DomainValidation.Money(amount, nameof(amount)),
            DomainValidation.Currency(currency, nameof(currency)),
            cardLastFour,
            mockScenario,
            createdAt,
            DomainValidation.EventTime(nextReconciliationAt, createdAt, nameof(nextReconciliationAt)));
    }

    public bool Approve(DateTimeOffset now, Guid? providerChargeId = null) =>
        Complete(PaymentStatus.Approved, now, providerChargeId, null);

    public bool Decline(DateTimeOffset now, Guid? providerChargeId = null, string? failureReason = null) =>
        Complete(PaymentStatus.Declined, now, providerChargeId, failureReason);

    public void RecordTimeout(DateTimeOffset now, DateTimeOffset nextReconciliationAt) =>
        ScheduleReconciliation(now, nextReconciliationAt, ReconciliationAttempts);

    public void RecordReconciliationAttempt(DateTimeOffset now, DateTimeOffset nextReconciliationAt)
    {
        if (ReconciliationAttempts == int.MaxValue)
        {
            throw new DomainRuleException("The reconciliation attempt count cannot increase further.");
        }

        ScheduleReconciliation(now, nextReconciliationAt, ReconciliationAttempts + 1);
    }

    private bool Complete(PaymentStatus outcome, DateTimeOffset now, Guid? providerChargeId, string? failureReason)
    {
        if (providerChargeId is { } chargeId)
        {
            DomainValidation.Id(chargeId, nameof(providerChargeId));
        }

        if (failureReason is not null)
        {
            failureReason = ValidatePaymentText(failureReason, nameof(failureReason));
        }

        if (Status != PaymentStatus.Pending)
        {
            if (Status == outcome &&
                (providerChargeId is null || ProviderChargeId == providerChargeId) &&
                (failureReason is null || FailureReason == failureReason))
            {
                return false;
            }

            throw new DomainRuleException("The payment attempt already has a different finalized result.");
        }

        now = DomainValidation.EventTime(now, UpdatedAt, nameof(now));
        Status = outcome;
        ProviderChargeId = providerChargeId;
        FailureReason = failureReason;
        CompletedAt = now;
        UpdatedAt = now;
        NextReconciliationAt = null;
        return true;
    }

    private void ScheduleReconciliation(DateTimeOffset now, DateTimeOffset nextReconciliationAt, int attemptCount)
    {
        if (Status != PaymentStatus.Pending)
        {
            throw new DomainRuleException("Only pending payments can be scheduled for reconciliation.");
        }

        now = DomainValidation.EventTime(now, UpdatedAt, nameof(now));
        nextReconciliationAt = DomainValidation.EventTime(nextReconciliationAt, now, nameof(nextReconciliationAt));

        ReconciliationAttempts = attemptCount;
        NextReconciliationAt = nextReconciliationAt;
        UpdatedAt = now;
    }

    private static string ValidateProviderKey(string providerKey) =>
        Guid.TryParse(providerKey, out _)
            ? providerKey
            : ValidatePaymentText(providerKey, nameof(providerKey));

    private static string ValidatePaymentText(string value, string parameterName)
    {
        value = DomainValidation.Text(value, parameterName);
        var digitCount = 0;
        foreach (var character in value)
        {
            if (char.IsDigit(character))
            {
                digitCount++;
                if (digitCount >= 12)
                {
                    throw new ArgumentException("Payment metadata must not contain a full card number.", parameterName);
                }
            }
            else if (!char.IsWhiteSpace(character) && character is not ('-' or '_' or '.'))
            {
                digitCount = 0;
            }
        }

        return value;
    }
}
