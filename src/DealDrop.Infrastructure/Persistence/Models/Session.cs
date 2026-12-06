namespace DealDrop.Infrastructure.Persistence.Models;

public sealed class Session
{
    public Guid Id { get; init; }
    public Guid UserId { get; init; }
    public string SessionTokenHash { get; init; } = string.Empty;
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
    public DateTimeOffset? RevokedAt { get; set; }
}
