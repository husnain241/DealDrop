using DealDrop.Application.Deals;
using DealDrop.Application.Payments;
using DealDrop.Application.Reservations;
using Microsoft.Extensions.Options;

namespace DealDrop.Worker;

internal sealed class Worker(IServiceScopeFactory scopes, ILogger<Worker> logger,
    IOptions<ReservationExpirationOptions> expiration, IOptions<PaymentOptions> payments) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(PollAsync<IDealLifecycleProcessor>("Deal lifecycle", TimeSpan.FromSeconds(5),
                (job, token) => job.ProcessDueAsync(token), stoppingToken),
            PollAsync<IReservationExpiration>("Reservation expiration", TimeSpan.FromSeconds(expiration.Value.PollSeconds),
                (job, token) => job.ExpireDueAsync(expiration.Value.BatchSize, token), stoppingToken),
            PollAsync<PaymentReconciliation>("Payment reconciliation", TimeSpan.FromSeconds(payments.Value.PollSeconds),
                (job, token) => job.ProcessDueAsync(id => logger.LogWarning(
                    "Payment {PaymentId} still has no definitive provider outcome. Stock remains held.", id), token), stoppingToken));

    private async Task PollAsync<T>(string jobName, TimeSpan interval, Func<T, CancellationToken, Task<int>> run,
        CancellationToken stoppingToken) where T : notnull
    {
        using var timer = new PeriodicTimer(interval);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await run(scope.ServiceProvider.GetRequiredService<T>(), stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(exception, "{JobName} processing failed. The next poll will recheck due work.", jobName);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
