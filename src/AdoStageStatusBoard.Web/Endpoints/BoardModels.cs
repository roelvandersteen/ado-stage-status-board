using AdoStageStatusBoard.Core.Models;
using AdoStageStatusBoard.Web.Ado;

namespace AdoStageStatusBoard.Web.Endpoints;

/// <summary>The URLs on the board, in display order.</summary>
internal sealed record BoardRequest(IReadOnlyList<string>? Urls);

/// <param name="Version">The app version, shown discreetly on the page.</param>
/// <param name="Throttle">Present while Azure DevOps is slowing the board down.</param>
/// <param name="Connection">Present while Azure DevOps cannot be used at all (rejected token, TLS failure).</param>
internal sealed record BoardResponse(
    DateTimeOffset GeneratedAt,
    string Version,
    ThrottleView? Throttle,
    ConnectionView? Connection,
    IReadOnlyList<BoardRunView> Runs);

/// <param name="RetryAt">When the board next tries Azure DevOps.</param>
internal sealed record ConnectionView(AdoConnectionProblem Problem, string Message, DateTimeOffset Since, DateTimeOffset RetryAt);

internal sealed record ThrottleView(DateTimeOffset? PausedUntil, double SlowdownFactor, string? Resource);

/// <summary>One tile's data for every environment and region, so the page can switch filters without a round trip.</summary>
/// <param name="Input">The URL as the user entered it.</param>
/// <param name="Loaded">False until the first refresh has finished.</param>
/// <param name="WebUrl">Where clicking the tile goes: the run, or the pipeline when no run is known.</param>
/// <param name="Error">Why the last refresh failed, or why the URL was rejected.</param>
/// <param name="ConnectionError">The error is the board-wide <see cref="BoardResponse.Connection" /> problem, shown once.</param>
/// <param name="Stages">Keyed by <c>{Environment}-{Region}</c>, e.g. <c>Prd-CUS</c>.</param>
internal sealed record BoardRunView(
    string Input,
    bool Loaded,
    string? WebUrl,
    string? PipelineName,
    string? BuildNumber,
    string? SourceBranch,
    RunStatus? RunStatus,
    DateTimeOffset? RefreshedAt,
    string? Error,
    bool ConnectionError,
    IReadOnlyDictionary<string, StageView>? Stages);

/// <param name="Name">The stage's display name as it appears in Azure DevOps.</param>
internal sealed record StageView(StageState State, string? Name, DateTimeOffset? StartTime, DateTimeOffset? FinishTime);
