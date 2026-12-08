namespace AdoStageStatusBoard.Core.Models;

/// <summary>What a tile shows for the selected environment and region.</summary>
public enum StageState
{
    NotStarted,
    WaitingForApproval,
    Running,
    Succeeded,
    SucceededWithIssues,
    Failed,
    Canceled,
    Skipped,

    /// <summary>The run has no stage for the selected environment and region.</summary>
    StageNotFound
}
