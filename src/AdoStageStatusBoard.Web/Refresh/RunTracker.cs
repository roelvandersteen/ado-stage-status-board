using System.Collections.Concurrent;
using AdoStageStatusBoard.Core.Models;

namespace AdoStageStatusBoard.Web.Refresh;

/// <summary>
/// The cache of runs on open boards, shared by every board tab: two tabs showing the same run cost one refresh.
/// Runs no board has asked for within <see cref="IdleTimeout" /> are dropped.
/// </summary>
public sealed class RunTracker(TimeProvider timeProvider)
{
    internal const int MaxRuns = 200;
    internal const string CapacityMessage = "Too many runs are being followed; close other boards first.";
    internal static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(3);

    private readonly ConcurrentDictionary<string, TrackedRun> _runs = new();

    /// <summary>Registers interest in the references (resetting their idle timer) and returns what is known about each.</summary>
    public IReadOnlyList<TrackedRunView> Track(IReadOnlyList<AdoReference> references)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        var views = new List<TrackedRunView>(references.Count);

        foreach (AdoReference reference in references)
        {
            if (!_runs.ContainsKey(reference.Key) && _runs.Count >= MaxRuns)
            {
                views.Add(new TrackedRunView(reference, null, new RunError(CapacityMessage, null, now)));
                continue;
            }

            TrackedRun run = _runs.AddOrUpdate(reference.Key, _ => new TrackedRun(reference, now), (_, existing) =>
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

    /// <summary>
    /// Evicts idle entries and claims the entries that are due. Claimed entries are marked in flight; the caller must
    /// refresh each and clear the flag.
    /// </summary>
    public IReadOnlyList<TrackedRun> TakeDue()
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        var due = new List<TrackedRun>();

        foreach ((string key, TrackedRun run) in _runs)
        {
            lock (run.Sync)
            {
                if (now - run.LastRequestedAt >= IdleTimeout && !run.InFlight)
                {
                    _runs.TryRemove(key, out _);
                    continue;
                }

                if (run.InFlight || run.NextRefreshAt > now)
                {
                    continue;
                }

                run.InFlight = true;
                due.Add(run);
            }
        }

        return due;
    }

    internal int Count => _runs.Count;
}
