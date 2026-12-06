namespace DealDrop.PaymentMock.Persistence;

public sealed class Charge
{
    public required Guid Id { get; init; }
    public required string IdempotencyKey { get; init; }
    public required Guid ReservationReference { get; init; }
    public required decimal Amount { get; init; }
    public required string Currency { get; init; }
    public required ChargeStatus Status { get; init; }
    public string? CardLastFour { get; init; }
    public required string Scenario { get; init; }
    public required ChargeOutcome ResolvedOutcome { get; init; }
    public required string RequestFingerprint { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? ResolveAt { get; init; }
    public DateTimeOffset? CompletedAt { get; init; }
}

public enum ChargeStatus
{
    Pending,
    Approved,
    Declined
}

public enum ChargeOutcome
{
    Approved,
    Declined
}
