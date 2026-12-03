using System.Collections.Concurrent;
using AdoStageStatusBoard.Core.Models;
using AdoStageStatusBoard.Web.Ado;

namespace AdoStageStatusBoard.Web.Refresh;

/// <summary>
/// The per-user cache of runs on boards. Entries are keyed by user and run, so data fetched with one user's token is
/// never served to another user. Runs no board has asked for within <see cref="IdleTimeout" /> are dropped.
/// </summary>
public sealed class RunTracker(TimeProvider timeProvider)
{
    internal const int MaxRunsPerUser = 100;
    internal static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(3);

    private readonly ConcurrentDictionary<string, TrackedRun> _runs = new();

    /// <summary>Registers interest in the references (resetting their idle timer) and returns what is known about each.</summary>
    public IReadOnlyList<TrackedRunView> Track(AdoCaller caller, IReadOnlyList<AdoReference> references)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        var views = new List<TrackedRunView>(references.Count);

        foreach (AdoReference reference in references)
        {
            TrackedRun run = _runs.AddOrUpdate(EntryKey(caller.Key, reference), _ => new TrackedRun(caller, reference, now), (_, existing) =>
            {
                lock (existing.Sync)
                {
                    existing.Caller = caller;
                    existing.LastRequestedAt = now;
                }

                return existing;
            });
            views.Add(run.ToView());
        }

        return views;
    }

    /// <summary>
    /// Evicts idle entries and claims the entries that are due, skipping users whose calls are paused. Claimed entries
    /// are marked in flight; the caller must refresh each and clear the flag.
    /// </summary>
    public IReadOnlyList<TrackedRun> TakeDue(Func<string, bool> isUserPaused)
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

                if (run.InFlight || run.NextRefreshAt > now || isUserPaused(run.UserKey))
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

    private static string EntryKey(string userKey, AdoReference reference) => $"{userKey}|{reference.Key}";
}
