namespace AdoStageStatusBoard.Core.Models;

/// <summary>The subset of an Azure DevOps build timeline record the board needs.</summary>
/// <param name="Type">Record type as reported by Azure DevOps, e.g. <c>Stage</c>, <c>Checkpoint</c>, <c>Checkpoint.Approval</c>.</param>
/// <param name="Name">Display name, e.g. <c>Dev-WE</c>.</param>
/// <param name="Identifier">YAML identifier, e.g. <c>Dev_WE</c>. Absent on some record types.</param>
public sealed record TimelineRecord(
    Guid Id,
    Guid? ParentId,
    string Type,
    string? Name,
    string? Identifier,
    TimelineRecordState State,
    TimelineRecordResult? Result,
    int? Order,
    DateTimeOffset? StartTime,
    DateTimeOffset? FinishTime);

/// <summary>Azure DevOps <c>TimelineRecordState</c>.</summary>
public enum TimelineRecordState
{
    Pending,
    InProgress,
    Completed
}

/// <summary>Azure DevOps <c>TaskResult</c>.</summary>
public enum TimelineRecordResult
{
    Succeeded,
    SucceededWithIssues,
    Failed,
    Canceled,
    Skipped,
    Abandoned
}

/// <summary>Timeline record types the board looks at.</summary>
public static class TimelineRecordTypes
{
    public const string Stage = "Stage";
    public const string Approval = "Checkpoint.Approval";
}
