namespace AdoStageStatusBoard.Core.Models;

/// <summary>The subset of an Azure DevOps build (pipeline run) the board shows.</summary>
public sealed record RunInfo(
    int BuildId,
    string BuildNumber,
    int DefinitionId,
    string DefinitionName,
    string? SourceBranch,
    RunStatus Status,
    TimelineRecordResult? Result,
    DateTimeOffset? QueueTime,
    DateTimeOffset? StartTime,
    DateTimeOffset? FinishTime);

/// <summary>Azure DevOps <c>BuildStatus</c>.</summary>
public enum RunStatus
{
    NotStarted,
    InProgress,
    Cancelling,
    Postponed,
    Completed
}
