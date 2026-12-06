namespace DealDrop.Infrastructure.Persistence.Models;

public sealed class IdempotencyRecord
{
    public Guid Id { get; init; }
    public Guid UserId { get; init; }
    public string Operation { get; init; } = string.Empty;
    public string IdempotencyKey { get; init; } = string.Empty;
    public string RequestFingerprint { get; init; } = string.Empty;
    public Guid? ReservationId { get; set; }
    public Guid? PaymentAttemptId { get; set; }
    public int? ResponseStatus { get; set; }

    // Only store replay-safe JSON. Request bodies and sensitive credentials are excluded.
    public string? ResponseBody { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
}
