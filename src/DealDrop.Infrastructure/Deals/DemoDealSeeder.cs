using DealDrop.Application.Accounts;
using DealDrop.Application.Analytics;
using DealDrop.Application.Deals;
using DealDrop.Domain.Common;
using DealDrop.Domain.Deals;
using DealDrop.Domain.Inventory;
using DealDrop.Infrastructure.Accounts;
using DealDrop.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DealDrop.Infrastructure.Deals;

public static class DealConfiguration
{
    public static void AddDealAnalytics(this IServiceCollection services)
    {
        services.AddScoped<IAnalyticsStore>(provider => provider.GetRequiredService<PostgresDealStore>());
        services.AddScoped<AnalyticsService>();
    }

    public static void AddDealManagement(this IServiceCollection services)
    {
        services.AddScoped<PostgresDealStore>();
        services.AddScoped<IDealStore>(provider => provider.GetRequiredService<PostgresDealStore>());
        services.AddScoped<IDealLifecycleProcessor>(provider => provider.GetRequiredService<PostgresDealStore>());
        services.AddScoped(provider => new DemoDealSeeder(provider.GetRequiredService<PostgresDealStore>()));
        services.AddScoped<DealService>();
    }
}

public sealed class DemoDealSeeder
{
    private readonly PostgresDealStore _deals;

    internal DemoDealSeeder(PostgresDealStore deals) => _deals = deals;

    public Task<int> SeedAsync(CancellationToken cancellationToken) => _deals.SeedDemoAsync(cancellationToken);
}

internal sealed partial class PostgresDealStore
{
    private static readonly DemoDeal[] DemoDeals =
    [
        new(Guid.Parse("5de8d247-873a-4fce-aa10-019b9a45c281"), "Canvas weekend bag", 24, true),
        new(Guid.Parse("674fa625-9a81-49fd-a087-e4e029d68f27"), "Stainless steel travel mug", 50, false),
        new(Guid.Parse("41f635ed-d0dd-4920-8f17-516973242f84"), "Portable reading light", 0, false),
    ];

    internal Task<int> SeedDemoAsync(CancellationToken cancellationToken) =>
        database.InTransactionAsync(logger, async () =>
        {
            // Serialize only this explicit seed operation. Normal deal writes use their per-deal row lock.
            await database.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({44524}, {510})", cancellationToken);
            var ids = DemoDeals.Select(entry => entry.Id).ToArray();
            var existing = await database.Deals.AsNoTracking().Where(deal => ids.Contains(deal.Id))
                .Select(deal => deal.Id).ToListAsync(cancellationToken);
            if (existing.Count == DemoDeals.Length)
            {
                return 0;
            }

            var email = AccountValidation.NormalizeEmail(DemoAccountSeeder.ManagerEmail);
            var owner = await (from user in database.Users
                               join membership in database.UserRoles on user.Id equals membership.UserId
                               join role in database.Roles on membership.RoleId equals role.Id
                               where user.NormalizedEmail == email && user.IsActive && role.Name == BusinessRoles.DealManager
                               select user.Id).SingleOrDefaultAsync(cancellationToken);
            if (owner == Guid.Empty)
            {
                throw new InvalidOperationException("Provision the active reviewer Deal Manager before seeding deals.");
            }

            var now = await database.DatabaseTimeAsync(cancellationToken);
            foreach (var entry in DemoDeals.Where(entry => !existing.Contains(entry.Id)))
            {
                var start = entry.Upcoming ? now.AddHours(2) : now.AddMinutes(-30);
                var createdAt = entry.Upcoming ? now : start.AddMinutes(-1);
                var deal = Deal.Create(entry.Id, owner, entry.Title, "Development demo deal",
                    "https://placehold.co/640x400/png", 49.99m, 24.99m, "USD", start, now.AddDays(1), 2, 300, createdAt);
                var (inventory, delta) = DealInventory.Initialize(entry.Id, entry.Stock, createdAt);
                deal.Schedule(createdAt);
                deal.RefreshStatus(inventory.AvailableStock, now);
                AddDeal(deal, inventory, StockLedgerEntry.Create(Guid.NewGuid(), entry.Id, null, null,
                    ActorType.System, StockMovementType.InitialStock, delta, "Demo initial stock", createdAt));
            }

            return DemoDeals.Length - existing.Count;
        }, cancellationToken);

    private sealed record DemoDeal(Guid Id, string Title, int Stock, bool Upcoming);
}
