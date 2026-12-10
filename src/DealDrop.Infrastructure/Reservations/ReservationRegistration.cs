using DealDrop.Application.Reservations;
using Microsoft.Extensions.DependencyInjection;

namespace DealDrop.Infrastructure.Reservations;

public static class ReservationRegistration
{
    public static void AddReservationManagement(this IServiceCollection services)
    {
        services.AddScoped<PostgresReservationStore>();
        services.AddScoped<IReservationStore>(provider => provider.GetRequiredService<PostgresReservationStore>());
        services.AddScoped<IReservationExpiration>(provider => provider.GetRequiredService<PostgresReservationStore>());
        services.AddScoped<ReservationService>();
    }
}
