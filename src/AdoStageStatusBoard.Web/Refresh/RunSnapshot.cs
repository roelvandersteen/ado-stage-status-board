using System.Net;
using AdoStageStatusBoard.Core.Models;

namespace AdoStageStatusBoard.Web.Refresh;

/// <summary>The last successfully fetched state of a run. Replaced as a whole on every refresh.</summary>
public sealed record RunSnapshot(RunReference Run, RunInfo Info, IReadOnlyList<TimelineRecord> Records, DateTimeOffset FetchedAt);

/// <summary>Why the last refresh failed. The previous snapshot, if any, stays available but is stale.</summary>
/// <param name="IsConnectionProblem">The failure affected every run (rejected token, TLS); the board shows it once.</param>
public sealed record RunError(string Message, HttpStatusCode? StatusCode, DateTimeOffset At, bool IsConnectionProblem);
