using System.Collections.Concurrent;
using DealDrop.Application.Deals;
using DealDrop.Application.Payments;
using DealDrop.Application.Reservations;
using DealDrop.Application.Waitlist;
using DealDrop.Worker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WorkerHost = DealDrop.Worker.Worker;

namespace DealDrop.UnitTests.Workers;

public sealed class WorkerTests
{
    [Theory]
    [InlineData(5, 1, 10)]
    [InlineData(5, 2, 20)]
    [InlineData(5, 20, 60)]
    [InlineData(1, 20, 60)]
    [InlineData(300, 1, 300)]
    public void FailureBackoffIsBounded(int pollSeconds, int failures, int expected) =>
        Assert.Equal(expected, WorkerHost.RetryDelaySeconds(pollSeconds, failures));

    [Fact]
    public async Task JobsRunIndependentlyAndShutdownDisposesActiveScopes()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var expirationStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var expirationCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lifecycleRecovered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var waitlistStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lifecycleScopes = 0;
        var disposedLifecycleScopes = 0;
        var expirationCalls = 0;
        var disposedExpiration = false;
        await using var provider = new ServiceCollection()
            .AddScoped<IDealLifecycleProcessor>(_ =>
            {
                var number = Interlocked.Increment(ref lifecycleScopes);
                return new LifecycleProbe((batch, _) =>
                {
                    Assert.Equal(7, batch);
                    if (number == 1)
                    {
                        throw new TimeoutException("An exception can carry private dependency data.");
                    }
                    lifecycleRecovered.TrySetResult();
                    return Task.FromResult(1);
                }, () => Interlocked.Increment(ref disposedLifecycleScopes));
            })
            .AddScoped<IReservationExpiration>(_ => new ExpirationProbe(async (batch, token) =>
            {
                Assert.Equal(13, batch);
                Interlocked.Increment(ref expirationCalls);
                expirationStarted.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                    return 0;
                }
                finally
                {
                    if (token.IsCancellationRequested)
                    {
                        expirationCancelled.TrySetResult();
                    }
                }
            }, () => disposedExpiration = true))
            .AddScoped<PaymentReconciliation>(_ => throw new TimeoutException())
            .AddScoped<IWaitlistProcessor>(_ => new WaitlistProbe((batch, _) =>
            {
                Assert.Equal(19, batch);
                waitlistStarted.TrySetResult();
                return Task.FromResult(0);
            }))
            .BuildServiceProvider();
        var logger = new RecordingLogger();
        using var worker = new WorkerHost(provider.GetRequiredService<IServiceScopeFactory>(), logger,
            Options.Create(new DealLifecycleOptions { PollSeconds = 1, BatchSize = 7 }),
            Options.Create(new ReservationExpirationOptions { PollSeconds = 1, BatchSize = 13 }),
            Options.Create(new PaymentOptions { PollSeconds = 1 }),
            Options.Create(new WaitlistOptions { PollSeconds = 1, BatchSize = 19 }));
        await worker.StartAsync(deadline.Token);
        try
        {
            await expirationStarted.Task.WaitAsync(deadline.Token);
            await waitlistStarted.Task.WaitAsync(deadline.Token);
            await lifecycleRecovered.Task.WaitAsync(deadline.Token);
            Assert.Equal(1, Volatile.Read(ref expirationCalls));
            Assert.True(Volatile.Read(ref disposedLifecycleScopes) > 0);
        }
        finally
        {
            await worker.StopAsync(deadline.Token);
        }

        Assert.True(expirationCancelled.Task.IsCompletedSuccessfully);
        Assert.True(disposedExpiration);
        Assert.True(worker.ExecuteTask!.IsCompletedSuccessfully);
        Assert.Equal(lifecycleScopes, disposedLifecycleScopes);
        Assert.Contains(logger.Messages, message => message.Contains("Payment reconciliation poll failed"));
        Assert.Contains(logger.Messages, message => message.Contains("Deal lifecycle completed a batch with 1 changes"));
        Assert.DoesNotContain(logger.Messages, message => message.Contains("private dependency data"));
        Assert.Equal(4, logger.Messages.Count(message => message.EndsWith(" stopped", StringComparison.Ordinal)));
    }

    private sealed class LifecycleProbe(Func<int, CancellationToken, Task<int>> run, Action dispose)
        : IDealLifecycleProcessor, IAsyncDisposable
    {
        public Task<int> ProcessDueAsync(int batchSize, CancellationToken cancellationToken) => run(batchSize, cancellationToken);
        public ValueTask DisposeAsync()
        {
            dispose();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class ExpirationProbe(Func<int, CancellationToken, Task<int>> run, Action dispose)
        : IReservationExpiration, IAsyncDisposable
    {
        public Task<int> ExpireDueAsync(int batchSize, CancellationToken cancellationToken) => run(batchSize, cancellationToken);
        public ValueTask DisposeAsync()
        {
            dispose();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class WaitlistProbe(Func<int, CancellationToken, Task<int>> run) : IWaitlistProcessor
    {
        public Task<int> ProcessDueAsync(int batchSize, CancellationToken cancellationToken) => run(batchSize, cancellationToken);
    }

    private sealed class RecordingLogger : ILogger<WorkerHost>
    {
        internal ConcurrentQueue<string> Messages { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Enqueue(formatter(state, exception));
    }
}
