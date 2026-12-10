using DealDrop.Application.Accounts;
using DealDrop.Infrastructure.Persistence;
using DealDrop.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DealDrop.Infrastructure.Accounts;

public sealed class AccountOptions
{
    public int SessionHours { get; set; } = 8;
}

public static class AccountConfiguration
{
    public static void AddDealDropAccounts(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AccountOptions>().Bind(configuration.GetSection("Accounts"))
            .Validate(options => options.SessionHours is >= 1 and <= 168).ValidateOnStart();
        services.AddSingleton(TimeProvider.System);
        services.AddIdentityCore<DealDropUser>(options =>
        {
            options.User.RequireUniqueEmail = true;
            options.User.AllowedUserNameCharacters = null!;
            // Application validation owns the passphrase policy, including Unicode code points.
            options.Password.RequiredLength = 1;
            options.Password.RequiredUniqueChars = 1;
            options.Password.RequireDigit = false;
            options.Password.RequireLowercase = false;
            options.Password.RequireUppercase = false;
            options.Password.RequireNonAlphanumeric = false;
        }).AddRoles<IdentityRole<Guid>>().AddEntityFrameworkStores<DealDropDbContext>();

        services.AddSingleton<Argon2idPasswordHasher>();
        services.AddSingleton<IPasswordHasher<DealDropUser>>(provider => provider.GetRequiredService<Argon2idPasswordHasher>());
        services.AddScoped<PostgresAccountStore>();
        services.AddScoped<IAccountStore>(provider => provider.GetRequiredService<PostgresAccountStore>());
        services.AddScoped<AccountService>();
        services.AddScoped(provider => new DemoAccountSeeder(provider.GetRequiredService<PostgresAccountStore>()));
    }
}

internal sealed record DemoAccount(string FullName, string Email, string Password, string Role);

public sealed class DemoAccountSeeder
{
    internal const string ManagerEmail = "manager@dealdrop.test";
    private readonly PostgresAccountStore _accounts;

    internal DemoAccountSeeder(PostgresAccountStore accounts) => _accounts = accounts;

    public Task<int> SeedAsync(string? admin, string? manager, string? reviewer, string? customers,
        CancellationToken cancellationToken)
    {
        var accounts = new List<DemoAccount>
        {
            new("Reviewer Admin", "admin@dealdrop.test", AccountValidation.RequirePassword(admin, true), BusinessRoles.Admin),
            new("Reviewer Deal Manager", ManagerEmail, AccountValidation.RequirePassword(manager, true), BusinessRoles.DealManager),
            new("Reviewer Customer", "reviewer@dealdrop.test", AccountValidation.RequirePassword(reviewer, true), BusinessRoles.Customer)
        };
        var customerPassword = AccountValidation.RequirePassword(customers, true);
        for (var number = 1; number <= 50; number++)
        {
            accounts.Add(new($"Test Customer {number}", $"customer{number:D2}@dealdrop.test", customerPassword, BusinessRoles.Customer));
        }

        return _accounts.SeedAsync(accounts, cancellationToken);
    }
}
