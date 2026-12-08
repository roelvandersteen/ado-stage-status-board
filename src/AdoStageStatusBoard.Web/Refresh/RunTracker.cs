using System.Collections.Concurrent;
using AdoStageStatusBoard.Core.Models;

namespace AdoStageStatusBoard.Web.Refresh;

/// <summary>
///     The cache of runs on open boards, shared by every board tab: two tabs showing the same run cost one refresh.
///     Runs no board has asked for within <see cref="IdleTimeout" /> are dropped.
/// </summary>
public sealed class RunTracker(TimeProvider timeProvider)
{
    internal const int MaxRuns = 200;
    internal const string CapacityMessage = "Too many runs are being followed; close other boards first.";
    internal static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(3);

    private readonly ConcurrentDictionary<string, TrackedRun> _runs = new();

    internal int Count => _runs.Count;

    /// <summary>Makes every entry due now, e.g. once Azure DevOps can be used again.</summary>
    public void MakeAllDue()
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        foreach (TrackedRun run in _runs.Values)
        {
            lock (run.Sync)
            {
                run.NextRefreshAt = now;
            }
        }
    }

    /// <summary>
    ///     Evicts idle entries and claims the entries that are due. Claimed entries are marked in flight; the caller must
    ///     refresh each and clear the flag.
    /// </summary>
    public IReadOnlyList<TrackedRun> TakeDue()
    {
        return Take(int.MaxValue, true);
    }

    /// <summary>
    ///     Evicts idle entries and claims one entry that is not in flight, due or not, to test whether Azure DevOps can be
    ///     used again. Null when there is none.
    /// </summary>
    public TrackedRun? TakeNext()
    {
        return Take(1, false).SingleOrDefault();
    }

    /// <summary>Registers interest in the references (resetting their idle timer) and returns what is known about each.</summary>
    public IReadOnlyList<TrackedRunView> Track(IReadOnlyList<AdoReference> references)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        var views = new List<TrackedRunView>(references.Count);

        foreach (AdoReference reference in references)
        {
            if (!_runs.ContainsKey(reference.Key) && _runs.Count >= MaxRuns)
            {
                views.Add(new TrackedRunView(reference, null, new RunError(CapacityMessage, null, now, false)));
                continue;
            }

            TrackedRun run = _runs.AddOrUpdate(reference.Key,
                _ => new TrackedRun(reference, now),
                (_, existing) =>
                {
                    lock (existing.Sync)
                    {
                        existing.LastRequestedAt = now;
                    }

                    return existing;
                });
            views.Add(run.ToView());
        }

        return views;
    }

    private List<TrackedRun> Take(int maxCount, bool dueOnly)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        var due = new List<TrackedRun>();

        foreach ((var key, TrackedRun run) in _runs)
        {
            lock (run.Sync)
            {
                if (now - run.LastRequestedAt >= IdleTimeout && !run.InFlight)
                {
                    _runs.TryRemove(key, out _);
                    continue;
                }

                if (run.InFlight || (dueOnly && run.NextRefreshAt > now) || due.Count >= maxCount)
                {
                    continue;
                }

                run.InFlight = true;
                due.Add(run);
            }
        }

        return due;
    }
}
