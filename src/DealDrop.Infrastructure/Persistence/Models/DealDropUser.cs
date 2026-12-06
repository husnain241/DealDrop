using Microsoft.AspNetCore.Identity;

namespace DealDrop.Infrastructure.Persistence.Models;

public sealed class DealDropUser : IdentityUser<Guid>
{
    public string FullName { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? DeactivatedAt { get; set; }
}
