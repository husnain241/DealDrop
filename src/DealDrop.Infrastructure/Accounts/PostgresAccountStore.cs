using System.Data;
using System.Security.Cryptography;
using System.Text;
using DealDrop.Application.Accounts;
using DealDrop.Infrastructure.Persistence;
using DealDrop.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace DealDrop.Infrastructure.Accounts;

internal sealed class PostgresAccountStore(
    DealDropDbContext database,
    UserManager<DealDropUser> users,
    RoleManager<IdentityRole<Guid>> roles,
    Argon2idPasswordHasher hasher,
    IOptions<AccountOptions> options,
    TimeProvider clock,
    ILogger<PostgresAccountStore> logger) : IAccountStore
{
    // One transaction-scoped lock serializes changes that can affect the active Admin set.
    private const int AdminLockScope = 44524;
    private const int AdminLockId = 59;
    private const int SessionTokenBytes = 32;

    public async Task<AccountDto> CreateCustomerAsync(string fullName, string email, string password,
        CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await EnsureRoleAsync(BusinessRoles.Customer, cancellationToken);
        var account = await CreateAccountAsync(fullName, email, password, BusinessRoles.Customer, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        LogAccountCreated(account);
        return account;
    }

    public async Task<CreatedSession> LoginAsync(string email, string password, CancellationToken cancellationToken)
    {
        var normalized = users.NormalizeEmail(email);
        var candidate = await database.Users.AsNoTracking().SingleOrDefaultAsync(
            user => user.NormalizedEmail == normalized, cancellationToken);
        var result = hasher.VerifyForLogin(candidate?.PasswordHash, password);
        if (candidate is null || result == PasswordVerificationResult.Failed)
        {
            throw RejectedLogin();
        }

        var upgradedHash = result == PasswordVerificationResult.SuccessRehashNeeded
            ? hasher.HashPassword(candidate, password)
            : null;

        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        var user = await LockAccountAsync(candidate.Id, cancellationToken);
        if (user is null || !user.IsActive || !string.Equals(user.PasswordHash, candidate.PasswordHash, StringComparison.Ordinal))
        {
            throw RejectedLogin();
        }

        var role = await ReadRoleAsync(user.Id, cancellationToken);
        if (!BusinessRoles.IsValid(role))
        {
            throw RejectedLogin();
        }

        var now = clock.GetUtcNow();
        if (upgradedHash is not null)
        {
            user.PasswordHash = upgradedHash;
            user.UpdatedAt = now;
            EnsureApplied(await users.UpdateAsync(user));
        }

        var credential = CreateCredential();
        var session = new Session
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            SessionTokenHash = HashCredential(credential)!,
            CreatedAt = now,
            ExpiresAt = now.AddHours(options.Value.SessionHours)
        };

        database.Sessions.Add(session);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        logger.LogInformation(new EventId(5100, "LoginSucceeded"), "Account {AccountId} logged in", user.Id);
        return new CreatedSession(ToAccount(user, role), credential, session.ExpiresAt);
    }

    public async Task<ActiveSession?> FindSessionAsync(string? credential, CancellationToken cancellationToken)
    {
        var hash = HashCredential(credential);
        if (hash is null)
        {
            return null;
        }

        var now = clock.GetUtcNow();
        var session = await (
            from entry in database.Sessions.AsNoTracking()
            join account in QueryAccounts() on entry.UserId equals account.User.Id
            where entry.SessionTokenHash == hash && entry.RevokedAt == null && entry.ExpiresAt > now && account.User.IsActive
            select new ActiveSession(entry.Id, new AccountDto(account.User.Id, account.User.FullName,
                account.User.Email!, account.Role ?? string.Empty, account.User.IsActive))).SingleOrDefaultAsync(cancellationToken);
        return BusinessRoles.IsValid(session?.User.Role) ? session : null;
    }

    public async Task LogoutAsync(string? credential, CancellationToken cancellationToken)
    {
        var hash = HashCredential(credential);
        if (hash is null)
        {
            return;
        }

        var now = clock.GetUtcNow();
        var revoked = await database.Sessions.Where(session => session.SessionTokenHash == hash && session.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(session => session.RevokedAt, now), cancellationToken);
        if (revoked > 0)
        {
            logger.LogInformation(new EventId(5105, "SessionRevoked"), "Current session revoked by logout");
        }
    }

    public async Task<AccountPage> ListAsync(int page, int pageSize, string? role, bool? isActive,
        CancellationToken cancellationToken)
    {
        var query = QueryAccounts();
        if (role is not null)
        {
            query = query.Where(account => account.Role == role);
        }

        if (isActive is { } active)
        {
            query = query.Where(account => account.User.IsActive == active);
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query.OrderBy(account => account.User.Email).ThenBy(account => account.User.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(account => new AccountDto(account.User.Id, account.User.FullName, account.User.Email!,
                account.Role ?? string.Empty, account.User.IsActive)).ToListAsync(cancellationToken);
        return new AccountPage(items, page, pageSize, totalCount);
    }

    public async Task<AccountDto> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await QueryAccounts().Where(account => account.User.Id == id)
            .Select(account => new AccountDto(account.User.Id, account.User.FullName, account.User.Email!,
                account.Role ?? string.Empty, account.User.IsActive)).SingleOrDefaultAsync(cancellationToken) ?? throw MissingUser();

    public async Task<AccountDto> CreateStaffAsync(Guid actorId, string fullName, string email, string password, string role,
        CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await LockAdminChangesAsync(cancellationToken);
        await RequireCurrentAdminAsync(actorId, cancellationToken);
        await EnsureRoleAsync(role, cancellationToken);
        var account = await CreateAccountAsync(fullName, email, password, role, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        LogAccountCreated(account);
        return account;
    }

    public async Task<AccountDto> SetRoleAsync(Guid actorId, Guid id, string role, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await LockAdminChangesAsync(cancellationToken);
        await RequireCurrentAdminAsync(actorId, cancellationToken);
        var user = await LockAccountAsync(id, cancellationToken) ?? throw MissingUser();
        var previousRole = await ReadRoleAsync(id, cancellationToken);
        if (previousRole == role)
        {
            return ToAccount(user, previousRole);
        }

        await PreserveActiveAdminAsync(user, previousRole, cancellationToken);
        await EnsureRoleAsync(role, cancellationToken);
        var now = clock.GetUtcNow();
        user.UpdatedAt = now;
        if (previousRole is not null)
        {
            EnsureApplied(await users.RemoveFromRoleAsync(user, previousRole));
        }

        EnsureApplied(await users.AddToRoleAsync(user, role));
        var revoked = await RevokeActiveSessionsAsync(id, now, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        logger.LogInformation(new EventId(5103, "AccountRoleChanged"),
            "Admin {ActorId} changed account {AccountId} to role {Role}; revoked {SessionCount} sessions", actorId, id, role, revoked);
        return ToAccount(user, role);
    }

    public async Task<AccountDto> SetStatusAsync(Guid actorId, Guid id, bool isActive, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await LockAdminChangesAsync(cancellationToken);
        await RequireCurrentAdminAsync(actorId, cancellationToken);
        var user = await LockAccountAsync(id, cancellationToken) ?? throw MissingUser();
        var role = await ReadRoleAsync(id, cancellationToken);
        if (isActive && !BusinessRoles.IsValid(role))
        {
            throw AdminConflict("Assign a valid role before activating the account.");
        }

        if (user.IsActive == isActive)
        {
            return ToAccount(user, role);
        }

        if (!isActive)
        {
            await PreserveActiveAdminAsync(user, role, cancellationToken);
        }

        var now = clock.GetUtcNow();
        user.IsActive = isActive;
        user.UpdatedAt = now;
        user.DeactivatedAt = isActive ? null : now;
        EnsureApplied(await users.UpdateAsync(user));
        var revoked = isActive ? 0 : await RevokeActiveSessionsAsync(id, now, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        logger.LogInformation(new EventId(5104, "AccountStatusChanged"),
            "Admin {ActorId} set account {AccountId} active status to {IsActive}; revoked {SessionCount} sessions",
            actorId, id, isActive, revoked);
        return ToAccount(user, role);
    }

    internal async Task<int> SeedAsync(IReadOnlyList<DemoAccount> entries, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await LockAdminChangesAsync(cancellationToken);
        await EnsureRoleAsync(BusinessRoles.Admin, cancellationToken);
        await EnsureRoleAsync(BusinessRoles.DealManager, cancellationToken);
        await EnsureRoleAsync(BusinessRoles.Customer, cancellationToken);
        var created = new List<AccountDto>();
        foreach (var entry in entries)
        {
            var existing = await users.FindByEmailAsync(entry.Email);
            if (existing is null)
            {
                created.Add(await CreateAccountAsync(entry.FullName, entry.Email, entry.Password, entry.Role, cancellationToken));
            }
            else if (await ReadRoleAsync(existing.Id, cancellationToken) != entry.Role)
            {
                throw AdminConflict("A demo email belongs to an existing account with a different role.");
            }
        }

        await transaction.CommitAsync(cancellationToken);
        foreach (var account in created)
        {
            LogAccountCreated(account);
        }

        return created.Count;
    }

    private async Task<AccountDto> CreateAccountAsync(string fullName, string email, string password, string role,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var now = clock.GetUtcNow();
        var user = new DealDropUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            FullName = fullName,
            Email = email,
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        try
        {
            var result = await users.CreateAsync(user, password);
            if (result.Errors.Any(error => error.Code is "DuplicateEmail" or "DuplicateUserName"))
            {
                throw DuplicateEmail();
            }

            EnsureApplied(result);
            EnsureApplied(await users.AddToRoleAsync(user, role));
            return ToAccount(user, role);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: "ux_users_normalized_email" or "ux_users_normalized_user_name"
        })
        {
            throw DuplicateEmail();
        }
    }

    private async Task RequireCurrentAdminAsync(Guid actorId, CancellationToken cancellationToken)
    {
        var isAdmin = await QueryAccounts().AnyAsync(account =>
            account.User.Id == actorId && account.User.IsActive && account.Role == BusinessRoles.Admin, cancellationToken);
        if (!isAdmin)
        {
            throw new AccountException("FORBIDDEN", "The operation requires an active Admin account.");
        }
    }

    private async Task PreserveActiveAdminAsync(DealDropUser user, string? role, CancellationToken cancellationToken)
    {
        if (user.IsActive && role == BusinessRoles.Admin && !await QueryAccounts().AnyAsync(account =>
                account.User.Id != user.Id && account.User.IsActive && account.Role == BusinessRoles.Admin, cancellationToken))
        {
            throw AdminConflict("Keep at least one active Admin account.");
        }
    }

    private Task LockAdminChangesAsync(CancellationToken cancellationToken) =>
        database.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock({AdminLockScope}, {AdminLockId})", cancellationToken);

    private Task<DealDropUser?> LockAccountAsync(Guid id, CancellationToken cancellationToken) =>
        database.Users.FromSql($"SELECT * FROM public.users WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync(cancellationToken);

    private Task<string?> ReadRoleAsync(Guid id, CancellationToken cancellationToken) =>
        (from membership in database.UserRoles.AsNoTracking()
         join role in database.Roles.AsNoTracking() on membership.RoleId equals role.Id
         where membership.UserId == id
         select role.Name).SingleOrDefaultAsync(cancellationToken);

    private async Task EnsureRoleAsync(string role, CancellationToken cancellationToken)
    {
        if (await roles.RoleExistsAsync(role))
        {
            return;
        }

        var normalized = roles.NormalizeKey(role);
        var id = Guid.NewGuid();
        var version = Guid.NewGuid().ToString();
        await database.Database.ExecuteSqlAsync($"""
            INSERT INTO public.roles (id, name, normalized_name, concurrency_stamp)
            VALUES ({id}, {role}, {normalized}, {version})
            ON CONFLICT (normalized_name) DO NOTHING
            """, cancellationToken);
    }

    private Task<int> RevokeActiveSessionsAsync(Guid id, DateTimeOffset now, CancellationToken cancellationToken) =>
        database.Sessions.Where(session => session.UserId == id && session.RevokedAt == null && session.ExpiresAt > now)
            .ExecuteUpdateAsync(setters => setters.SetProperty(session => session.RevokedAt, now), cancellationToken);

    private IQueryable<AccountRow> QueryAccounts() =>
        from user in database.Users.AsNoTracking()
        join assignment in database.UserRoles.AsNoTracking() on user.Id equals assignment.UserId into assignments
        from assignment in assignments.DefaultIfEmpty()
        join role in database.Roles.AsNoTracking() on assignment.RoleId equals role.Id into roleMatches
        from role in roleMatches.DefaultIfEmpty()
        select new AccountRow { User = user, Role = role.Name };

    private sealed class AccountRow
    {
        public required DealDropUser User { get; init; }
        public string? Role { get; init; }
    }

    private static AccountDto ToAccount(DealDropUser user, string? role) =>
        new(user.Id, user.FullName, user.Email!, role ?? string.Empty, user.IsActive);

    private static void EnsureApplied(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw AdminConflict("The account change could not be applied.");
        }
    }

    private static string CreateCredential()
    {
        Span<byte> tokenBytes = stackalloc byte[SessionTokenBytes];
        try
        {
            RandomNumberGenerator.Fill(tokenBytes);
            return Convert.ToHexStringLower(tokenBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(tokenBytes);
        }
    }

    private static string? HashCredential(string? credential)
    {
        if (credential?.Length != SessionTokenBytes * 2
            || credential.Any(character => character is not (>= '0' and <= '9' or >= 'a' and <= 'f')))
        {
            return null;
        }

        Span<byte> bytes = stackalloc byte[SessionTokenBytes * 2];
        try
        {
            Encoding.ASCII.GetBytes(credential, bytes);
            return Convert.ToHexStringLower(SHA256.HashData(bytes));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    private void LogAccountCreated(AccountDto account) =>
        logger.LogInformation(new EventId(5102, "AccountCreated"), "Created account {AccountId} with role {Role}",
            account.Id, account.Role);

    private AccountException RejectedLogin()
    {
        logger.LogInformation(new EventId(5101, "LoginRejected"), "Authentication failed");
        return new AccountException("INVALID_CREDENTIALS", "Email or password is incorrect.");
    }

    private static AccountException DuplicateEmail() => new("EMAIL_ALREADY_EXISTS", "An account already uses that email.");
    private static AccountException MissingUser() => new("RESOURCE_NOT_FOUND", "The account does not exist.");
    private static AccountException AdminConflict(string message) => new("ADMIN_STATE_CONFLICT", message);
}
