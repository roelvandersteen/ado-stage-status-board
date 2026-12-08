using AdoStageStatusBoard.Core.Models;

namespace AdoStageStatusBoard.Core.Stages;

/// <summary>The tile state for one environment and region, with the matched stage record when there is one.</summary>
public sealed record StageEvaluation(StageState State, TimelineRecord? Stage);
