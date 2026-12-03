using System.Collections.Concurrent;
using AdoStageStatusBoard.Web.Ado;

namespace AdoStageStatusBoard.Web.Refresh;

/// <summary>
/// Ticks every second and refreshes the tracked runs that are due. Browsers never trigger Azure DevOps calls; only this
/// scheduler does. Each user gets at most <see cref="MaxConcurrentPerUser" /> calls in flight, and a user whose calls
/// Azure DevOps has paused (<c>Retry-After</c>) is skipped until the pause ends.
/// </summary>
public sealed class RefreshScheduler(
    RunTracker runTracker,
    AdoRateLimitTracker rateLimitTracker,
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<RefreshScheduler> logger) : BackgroundService
{
    internal const int MaxConcurrentPerUser = 4;
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    private readonly ConcurrentDictionary<string, SemaphoreSlim> _userGates = new();
    private readonly ConcurrentDictionary<Task, byte> _pending = new();

    /// <summary>Starts refreshing every due run and returns a task that completes when those refreshes are done.</summary>
    internal Task RefreshDueAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        IReadOnlyList<TrackedRun> due = runTracker.TakeDue(user => rateLimitTracker.GetStatus(user).PausedUntil > now);
        return Task.WhenAll(due.Select(run => RefreshOneAsync(run, cancellationToken)));
    }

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

    private async Task RefreshOneAsync(TrackedRun run, CancellationToken cancellationToken)
    {
        SemaphoreSlim gate = _userGates.GetOrAdd(run.UserKey, _ => new SemaphoreSlim(MaxConcurrentPerUser));

        try
        {
            await gate.WaitAsync(cancellationToken);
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
            gate.Release();
        }
    }
}
