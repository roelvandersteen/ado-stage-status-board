using System.Net;
using AdoStageStatusBoard.Core.Models;
using AdoStageStatusBoard.Core.Stages;
using AdoStageStatusBoard.Web.Ado;

namespace AdoStageStatusBoard.Web.Refresh;

/// <summary>Refreshes one tracked run from Azure DevOps and schedules its next refresh.</summary>
public sealed class RunRefresher(IAdoClient adoClient, AdoRateLimitTracker rateLimitTracker, TimeProvider timeProvider, ILogger<RunRefresher> logger)
{
    internal const double Jitter = 0.1;

    internal const string NoMainRunMessage = "This pipeline has no run on main yet.";
    internal const string UnexpectedErrorMessage = "Refreshing this run failed unexpectedly.";
    internal static readonly TimeSpan ActiveInterval = TimeSpan.FromSeconds(20);
    internal static readonly TimeSpan WaitingInterval = TimeSpan.FromSeconds(60);
    internal static readonly TimeSpan CompletedInterval = TimeSpan.FromMinutes(5);
    internal static readonly TimeSpan ErrorInterval = TimeSpan.FromSeconds(60);
    internal static readonly TimeSpan PermanentErrorInterval = TimeSpan.FromMinutes(5);
    internal static readonly TimeSpan ResolveInterval = TimeSpan.FromMinutes(2);

    public async Task RefreshAsync(TrackedRun run, CancellationToken cancellationToken)
    {
        RunSnapshot? previous;
        DateTimeOffset nextResolveAt;
        lock (run.Sync)
        {
            previous = run.Snapshot;
            nextResolveAt = run.NextResolveAt;
        }

        RunSnapshot? snapshot = previous;
        RunError? error = null;
        DateTimeOffset now = timeProvider.GetUtcNow();

        try
        {
            (snapshot, nextResolveAt) = await FetchAsync(run.Reference, previous, nextResolveAt, now, cancellationToken);
        }
        catch (AdoRequestException exception)
        {
            // A connection problem is logged once by AdoConnectionMonitor, not for every run.
            logger.Log(exception.ConnectionProblem is null ? LogLevel.Information : LogLevel.Debug,
                "Refreshing {Run} failed: {Message}",
                run.Reference.Key,
                exception.Message);
            error = new RunError(exception.Message, exception.StatusCode, now, exception.ConnectionProblem is not null);
        }
        catch (NoMainRunException)
        {
            snapshot = null;
            error = new RunError(NoMainRunMessage, null, now, false);
            nextResolveAt = now + ResolveInterval;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "Refreshing {Run} failed unexpectedly", run.Reference.Key);
            error = new RunError(UnexpectedErrorMessage, null, now, false);
        }
        finally
        {
            lock (run.Sync)
            {
                run.InFlight = false;
            }
        }

        var slowdown = rateLimitTracker.GetStatus().SlowdownFactor;
        TimeSpan interval = Scale(NextInterval(snapshot, error), slowdown * (1 + (Random.Shared.NextDouble() * 2 - 1) * Jitter));

        lock (run.Sync)
        {
            run.Snapshot = snapshot;
            run.Error = error;
            run.NextResolveAt = nextResolveAt;
            run.NextRefreshAt = now + interval;
        }
    }

    /// <summary>
    ///     How long to wait before the next refresh, before slowdown and jitter: fast while a stage is actually running,
    ///     slower while the run waits (queued, pending stages, approvals), slowest once completed — a stage can still be re-run.
    /// </summary>
    internal static TimeSpan NextInterval(RunSnapshot? snapshot, RunError? error)
    {
        if (error is not null)
        {
            return error.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden ? PermanentErrorInterval : ErrorInterval;
        }

        if (snapshot is null || snapshot.Info.Status == RunStatus.Completed)
        {
            return CompletedInterval;
        }

        var stageRunning = snapshot.Records.Where(record => record.Type == TimelineRecordTypes.Stage)
            .Any(stage => StageStateMapper.Map(stage, [.. snapshot.Records]) == StageState.Running);

        return stageRunning ? ActiveInterval : WaitingInterval;
    }

    private async Task<(RunSnapshot Snapshot, DateTimeOffset NextResolveAt)> FetchAsync(AdoReference reference, RunSnapshot? previous,
        DateTimeOffset nextResolveAt, DateTimeOffset now, CancellationToken cancellationToken)
    {
        RunReference runReference;
        RunInfo? info = null;

        switch (reference)
        {
            case RunReference run:
                runReference = run;
                break;
            case PipelineReference pipeline when previous is null || nextResolveAt <= now:
                info = await adoClient.GetLatestMainRunAsync(pipeline, cancellationToken) ?? throw new NoMainRunException();
                runReference = new RunReference(pipeline.CollectionUri, pipeline.Project, info.BuildId);
                nextResolveAt = now + ResolveInterval;
                break;
            case PipelineReference:
                runReference = previous.Run;
                break;
            default:
                throw new InvalidOperationException($"Unsupported reference {reference.GetType().Name}.");
        }

        info ??= await adoClient.GetRunAsync(runReference, cancellationToken);
        var records = await adoClient.GetTimelineAsync(runReference, cancellationToken);
        return (new RunSnapshot(runReference, info, records, now), nextResolveAt);
    }

    private static TimeSpan Scale(TimeSpan interval, double factor)
    {
        return TimeSpan.FromTicks((long)(interval.Ticks * factor));
    }

    private sealed class NoMainRunException : Exception;
}
