using System.Diagnostics;
using DealDrop.Application.Deals;
using DealDrop.Application.Payments;
using DealDrop.Application.Reservations;
using DealDrop.Application.Waitlist;
using DealDrop.Domain.Common;
using Microsoft.Extensions.Options;
using Npgsql;

namespace DealDrop.Worker;

internal sealed class Worker(IServiceScopeFactory scopes, ILogger<Worker> logger,
    IOptions<DealLifecycleOptions> lifecycle, IOptions<ReservationExpirationOptions> expiration,
    IOptions<PaymentOptions> payments, IOptions<WaitlistOptions> waitlist) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(PollAsync<IDealLifecycleProcessor>("Deal lifecycle", lifecycle.Value.PollSeconds, lifecycle.Value.BatchSize,
                (job, batch, token) => job.ProcessDueAsync(batch, token), stoppingToken),
            PollAsync<IReservationExpiration>("Reservation expiration", expiration.Value.PollSeconds, expiration.Value.BatchSize,
                (job, batch, token) => job.ExpireDueAsync(batch, token), stoppingToken),
            PollAsync<IWaitlistProcessor>("Waitlist", waitlist.Value.PollSeconds, waitlist.Value.BatchSize,
                (job, batch, token) => job.ProcessDueAsync(batch, token), stoppingToken),
            PollAsync<PaymentReconciliation>("Payment reconciliation", payments.Value.PollSeconds, payments.Value.BatchSize,
                (job, _, token) => job.ProcessDueAsync((id, count, age) => logger.LogWarning(
                    "Payment {PaymentId} remains pending after {PendingSeconds} seconds and {AttemptCount} reconciliation attempts; stock remains held.",
                    id, (long)age.TotalSeconds, count), token), stoppingToken));

    private async Task PollAsync<T>(string jobName, int pollSeconds, int batchSize,
        Func<T, int, CancellationToken, Task<int>> run,
        CancellationToken stoppingToken) where T : notnull
    {
        var failures = 0;
        logger.LogInformation("{JobName} started with a {PollSeconds}s interval and batch size {BatchSize}",
            jobName, pollSeconds, batchSize);
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var delay = pollSeconds;
                try
                {
                    var started = Stopwatch.GetTimestamp();
                    int changed;
                    await using (var scope = scopes.CreateAsyncScope())
                    {
                        changed = await run(scope.ServiceProvider.GetRequiredService<T>(), batchSize, stoppingToken);
                    }
                    if (failures > 0 || changed > 0)
                    {
                        logger.LogInformation("{JobName} completed a batch with {ChangedCount} changes in {ElapsedMs} ms after {FailureCount} failed polls",
                            jobName, changed, Stopwatch.GetElapsedTime(started).TotalMilliseconds, failures);
                    }
                    failures = 0;
                }
                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
                {
                    failures = Math.Min(failures, int.MaxValue - 1) + 1;
                    delay = RetryDelaySeconds(pollSeconds, failures);
                    if (failures == 1 || failures % 10 == 0)
                    {
                        var cause = exception.GetBaseException();
                        var reason = cause is DomainRuleException ? cause.Message : cause.GetType().Name;
                        logger.LogError("{JobName} poll failed ({FailureReason}, SQLSTATE {SqlState}) after {FailureCount} consecutive failures; retrying in {RetrySeconds}s",
                            jobName, reason, (cause as PostgresException)?.SqlState, failures, delay);
                    }
                }

                await Task.Delay(TimeSpan.FromSeconds(delay), stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stop once the active batch has unwound and released its scope.
        }
        finally
        {
            logger.LogInformation("{JobName} stopped", jobName);
        }
    }

    internal static int RetryDelaySeconds(int pollSeconds, int failures) =>
        Math.Min(Math.Max(60, pollSeconds), pollSeconds * (1 << Math.Min(failures, 6)));
}
