namespace DealDrop.Application.Accounts;

public static class BusinessRoles
{
    public const string Admin = "Admin";
    public const string DealManager = "DealManager";
    public const string Customer = "Customer";

    public static bool IsValid(string? role) => role is Admin or DealManager or Customer;
}

public sealed record AccountDto(Guid Id, string FullName, string Email, string Role, bool IsActive);

public sealed record AccountPage(IReadOnlyList<AccountDto> Items, int Page, int PageSize, int TotalCount);

public sealed record ActiveSession(Guid SessionId, AccountDto User);

public sealed class CreatedSession(AccountDto user, string credential, DateTimeOffset expiresAt)
{
    public AccountDto User { get; } = user;
    public string Credential { get; } = credential;
    public DateTimeOffset ExpiresAt { get; } = expiresAt;
}

public sealed class AccountException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public interface IAccountStore
{
    Task<AccountDto> CreateCustomerAsync(string fullName, string email, string password, CancellationToken cancellationToken);
    Task<CreatedSession> LoginAsync(string email, string password, CancellationToken cancellationToken);
    Task<ActiveSession?> FindSessionAsync(string? credential, CancellationToken cancellationToken);
    Task LogoutAsync(string? credential, CancellationToken cancellationToken);
    Task<AccountPage> ListAsync(int page, int pageSize, string? role, bool? isActive, CancellationToken cancellationToken);
    Task<AccountDto> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<AccountDto> CreateStaffAsync(Guid actorId, string fullName, string email, string password, string role,
        CancellationToken cancellationToken);
    Task<AccountDto> SetRoleAsync(Guid actorId, Guid id, string role, CancellationToken cancellationToken);
    Task<AccountDto> SetStatusAsync(Guid actorId, Guid id, bool isActive, CancellationToken cancellationToken);
}
