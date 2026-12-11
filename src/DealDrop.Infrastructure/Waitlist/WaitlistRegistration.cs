using DealDrop.Application.Waitlist;
using Microsoft.Extensions.DependencyInjection;

namespace DealDrop.Infrastructure.Waitlist;

public static class WaitlistRegistration
{
    public static void AddWaitlistManagement(this IServiceCollection services)
    {
        services.AddOptions<WaitlistOptions>().BindConfiguration("Waitlist")
            .Validate(options => options.OfferDurationSeconds is >= 1 and <= 3600 &&
                options.PollSeconds is >= 1 and <= 300 && options.BatchSize is >= 1 and <= 1000,
                "Waitlist requires offer duration of 1–3600 seconds, poll interval of 1–300 seconds, and batch size of 1–1000.")
            .ValidateOnStart();
        services.AddScoped<WaitlistAllocation>();
        services.AddScoped<PostgresWaitlistStore>();
        services.AddScoped<IWaitlistStore>(provider => provider.GetRequiredService<PostgresWaitlistStore>());
        services.AddScoped<IWaitlistProcessor>(provider => provider.GetRequiredService<PostgresWaitlistStore>());
        services.AddScoped<WaitlistService>();
    }
}
