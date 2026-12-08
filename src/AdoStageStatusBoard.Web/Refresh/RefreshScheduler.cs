using System.Collections.Concurrent;
using AdoStageStatusBoard.Web.Ado;

namespace AdoStageStatusBoard.Web.Refresh;

/// <summary>
///     Ticks every second and refreshes the tracked runs that are due. Browsers never trigger Azure DevOps calls; only this
///     scheduler does. At most <see cref="MaxConcurrent" /> calls are in flight, and nothing is refreshed while Azure DevOps
///     has paused the board (<c>Retry-After</c>). While Azure DevOps cannot be used at all (see
///     <see cref="AdoConnectionMonitor" />), one run at a time tests the connection after each backoff; once it works
///     again, every run is refreshed straight away.
/// </summary>
public sealed class RefreshScheduler(
    RunTracker runTracker,
    AdoRateLimitTracker rateLimitTracker,
    AdoConnectionMonitor connectionMonitor,
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<RefreshScheduler> logger) : BackgroundService
{
    internal const int MaxConcurrent = 4;
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);
    private readonly Lock _connectionSync = new();

    private readonly SemaphoreSlim _gate = new(MaxConcurrent);
    private readonly ConcurrentDictionary<Task, byte> _pending = new();
    private Task _probe = Task.CompletedTask;
    private bool _wasDisconnected;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Tick, timeProvider);

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                Task batch = RefreshDueAsync(stoppingToken);
                _pending.TryAdd(batch, 0);
                _ = batch.ContinueWith(completed => _pending.TryRemove(completed, out _), TaskScheduler.Default);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }

        await Task.WhenAll(_pending.Keys).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    /// <summary>Starts refreshing every due run and returns a task that completes when those refreshes are done.</summary>
    internal Task RefreshDueAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        if (rateLimitTracker.GetStatus().PausedUntil > now)
        {
            return Task.CompletedTask;
        }

        AdoConnectionStatus? connection = connectionMonitor.GetStatus();
        lock (_connectionSync)
        {
            if (connection is not null)
            {
                _wasDisconnected = true;
                if (connection.RetryAt > now || !_probe.IsCompleted)
                {
                    return Task.CompletedTask;
                }

                _probe = runTracker.TakeNext() is { } probe ? RefreshOneAsync(probe, cancellationToken) : Task.CompletedTask;
                return _probe;
            }

            if (_wasDisconnected)
            {
                _wasDisconnected = false;
                runTracker.MakeAllDue();
            }
        }

        var due = runTracker.TakeDue();
        return Task.WhenAll(due.Select(run => RefreshOneAsync(run, cancellationToken)));
    }

    private async Task RefreshOneAsync(TrackedRun run, CancellationToken cancellationToken)
    {
        try
        {
            await _gate.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            lock (run.Sync)
            {
                run.InFlight = false;
            }

            return;
        }

        try
        {
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<RunRefresher>().RefreshAsync(run, cancellationToken);
        }
        catch (Exception exception)
        {
            lock (run.Sync)
            {
                run.InFlight = false;
            }

            if (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "Refreshing {Run} failed", run.Reference.Key);
            }
        }
        finally
        {
            _gate.Release();
        }
    }
}
