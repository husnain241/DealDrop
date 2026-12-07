namespace DealDrop.Application.Accounts;

public sealed class AccountService(IAccountStore accounts)
{
    public Task<AccountDto> RegisterAsync(string? fullName, string? email, string? password,
        CancellationToken cancellationToken) => accounts.CreateCustomerAsync(
            AccountValidation.RequireFullName(fullName), AccountValidation.RequireEmail(email),
            AccountValidation.RequirePassword(password, forNewAccount: true), cancellationToken);

    public Task<CreatedSession> LoginAsync(string? email, string? password, CancellationToken cancellationToken) =>
        accounts.LoginAsync(AccountValidation.RequireEmail(email), AccountValidation.RequirePassword(password, forNewAccount: false),
            cancellationToken);

    public Task<ActiveSession?> FindSessionAsync(string? credential, CancellationToken cancellationToken) =>
        accounts.FindSessionAsync(credential, cancellationToken);

    public Task LogoutAsync(string? credential, CancellationToken cancellationToken) =>
        accounts.LogoutAsync(credential, cancellationToken);

    public Task<AccountPage> ListAsync(int page, int pageSize, string? role, bool? isActive,
        CancellationToken cancellationToken)
    {
        AccountValidation.RequirePagination(page, pageSize);
        return accounts.ListAsync(page, pageSize, role is null ? null : AccountValidation.RequireRole(role), isActive,
            cancellationToken);
    }

    public Task<AccountDto> GetAsync(Guid id, CancellationToken cancellationToken) => accounts.GetAsync(id, cancellationToken);

    public Task<AccountDto> CreateStaffAsync(Guid actorId, string? fullName, string? email, string? password, string? role,
        CancellationToken cancellationToken)
    {
        if (role is not (BusinessRoles.Admin or BusinessRoles.DealManager))
        {
            throw AccountValidation.Invalid("A staff account must be Admin or DealManager.");
        }

        return accounts.CreateStaffAsync(actorId, AccountValidation.RequireFullName(fullName), AccountValidation.RequireEmail(email),
            AccountValidation.RequirePassword(password, forNewAccount: true), role, cancellationToken);
    }

    public Task<AccountDto> SetRoleAsync(Guid actorId, Guid id, string? role, CancellationToken cancellationToken) =>
        accounts.SetRoleAsync(actorId, id, AccountValidation.RequireRole(role), cancellationToken);

    public Task<AccountDto> SetStatusAsync(Guid actorId, Guid id, bool isActive, CancellationToken cancellationToken) =>
        accounts.SetStatusAsync(actorId, id, isActive, cancellationToken);
}
