using AdoStageStatusBoard.Core.Models;
using AdoStageStatusBoard.Web.Ado;

namespace AdoStageStatusBoard.Web.Refresh;

/// <summary>
/// One run or pipeline a user's board shows, with its refresh schedule. Mutable state is guarded by
/// <see cref="Sync" />; snapshots themselves are immutable.
/// </summary>
public sealed class TrackedRun(AdoCaller caller, AdoReference reference, DateTimeOffset now)
{
    public object Sync { get; } = new();

    public AdoReference Reference { get; } = reference;

    public string UserKey { get; } = caller.Key;

    /// <summary>The principal from the user's most recent board request; used to acquire their token.</summary>
    public AdoCaller Caller { get; set; } = caller;

    public DateTimeOffset LastRequestedAt { get; set; } = now;

    public DateTimeOffset NextRefreshAt { get; set; } = now;

    public bool InFlight { get; set; }

    public RunSnapshot? Snapshot { get; set; }

    public RunError? Error { get; set; }

    /// <summary>For a pipeline: when to look for a newer run on <c>main</c> again.</summary>
    public DateTimeOffset NextResolveAt { get; set; } = now;

    public TrackedRunView ToView()
    {
        lock (Sync)
        {
            return new TrackedRunView(Reference, Snapshot, Error);
        }
    }
}

/// <summary>A consistent read of a <see cref="TrackedRun" /> for the board API.</summary>
public sealed record TrackedRunView(AdoReference Reference, RunSnapshot? Snapshot, RunError? Error);
