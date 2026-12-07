using DealDrop.Application.Deals;

namespace DealDrop.Worker;

internal sealed class Worker(IServiceScopeFactory scopes, ILogger<Worker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var lifecycle = scope.ServiceProvider.GetRequiredService<IDealLifecycleProcessor>();
                await lifecycle.ProcessDueAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(exception, "Deal lifecycle processing failed. The next poll will recheck due deals.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
