using AdoStageStatusBoard.Core.Models;

namespace AdoStageStatusBoard.Web.Endpoints;

/// <summary>The URLs on the board, in display order.</summary>
internal sealed record BoardRequest(IReadOnlyList<string>? Urls);

/// <param name="Throttle">Present while Azure DevOps is slowing this user down.</param>
internal sealed record BoardResponse(DateTimeOffset GeneratedAt, ThrottleView? Throttle, IReadOnlyList<BoardRunView> Runs);

internal sealed record ThrottleView(DateTimeOffset? PausedUntil, double SlowdownFactor, string? Resource);

/// <summary>One tile's data for every environment and region, so the page can switch filters without a round trip.</summary>
/// <param name="Input">The URL as the user entered it.</param>
/// <param name="Loaded">False until the first refresh has finished.</param>
/// <param name="WebUrl">Where clicking the tile goes: the run, or the pipeline when no run is known.</param>
/// <param name="Error">Why the last refresh failed, or why the URL was rejected.</param>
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
    IReadOnlyDictionary<string, StageView>? Stages);

/// <param name="Name">The stage's display name as it appears in Azure DevOps.</param>
internal sealed record StageView(StageState State, string? Name, DateTimeOffset? StartTime, DateTimeOffset? FinishTime);
