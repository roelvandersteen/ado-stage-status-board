using AdoStageStatusBoard.Core.Models;

namespace AdoStageStatusBoard.Web.Refresh;

/// <summary>
///     One run or pipeline on the board, with its refresh schedule. Mutable state is guarded by <see cref="Sync" />;
///     snapshots themselves are immutable.
/// </summary>
public sealed class TrackedRun(AdoReference reference, DateTimeOffset now)
{
    public RunError? Error { get; set; }

    public bool InFlight { get; set; }

    public DateTimeOffset LastRequestedAt { get; set; } = now;

    public DateTimeOffset NextRefreshAt { get; set; } = now;

    /// <summary>For a pipeline: when to look for a newer run on <c>main</c> again.</summary>
    public DateTimeOffset NextResolveAt { get; set; } = now;

    public AdoReference Reference { get; } = reference;

    public RunSnapshot? Snapshot { get; set; }
    public object Sync { get; } = new();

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
