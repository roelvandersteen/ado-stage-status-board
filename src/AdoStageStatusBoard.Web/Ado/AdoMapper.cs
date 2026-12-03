using AdoStageStatusBoard.Core.Models;

namespace AdoStageStatusBoard.Web.Ado;

/// <summary>Maps Azure DevOps wire shapes to Core records. Enum values arrive as camelCase strings.</summary>
internal static class AdoMapper
{
    public static RunInfo ToRunInfo(AdoBuildDto dto) =>
        new(dto.Id,
            dto.BuildNumber ?? dto.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            dto.Definition?.Id ?? 0,
            dto.Definition?.Name ?? string.Empty,
            dto.SourceBranch,
            ToRunStatus(dto.Status),
            ToResult(dto.Result),
            dto.QueueTime,
            dto.StartTime,
            dto.FinishTime);

    public static List<TimelineRecord> ToTimelineRecords(AdoTimelineDto? dto) =>
        dto?.Records?.Where(record => record.Type is not null).Select(ToTimelineRecord).ToList() ?? [];

    private static TimelineRecord ToTimelineRecord(AdoTimelineRecordDto dto) =>
        new(dto.Id, dto.ParentId, dto.Type!, dto.Name, dto.Identifier, ToRecordState(dto.State), ToResult(dto.Result), dto.Order, dto.StartTime,
            dto.FinishTime);

    internal static RunStatus ToRunStatus(string? value) =>
        value?.ToLowerInvariant() switch
        {
            "inprogress" => RunStatus.InProgress,
            "cancelling" => RunStatus.Cancelling,
            "postponed" => RunStatus.Postponed,
            "completed" => RunStatus.Completed,
            _ => RunStatus.NotStarted
        };

    internal static TimelineRecordState ToRecordState(string? value) =>
        value?.ToLowerInvariant() switch
        {
            "inprogress" => TimelineRecordState.InProgress,
            "completed" => TimelineRecordState.Completed,
            _ => TimelineRecordState.Pending
        };

    internal static TimelineRecordResult? ToResult(string? value) =>
        value?.ToLowerInvariant() switch
        {
            "succeeded" => TimelineRecordResult.Succeeded,
            "succeededwithissues" or "partiallysucceeded" => TimelineRecordResult.SucceededWithIssues,
            "failed" => TimelineRecordResult.Failed,
            "canceled" => TimelineRecordResult.Canceled,
            "skipped" => TimelineRecordResult.Skipped,
            "abandoned" => TimelineRecordResult.Abandoned,
            _ => null
        };
}
