namespace AdoStageStatusBoard.Web.Ado;

// Wire shapes of the Azure DevOps Build REST API (api-version 7.1). Only the fields the board reads are declared;
// AdoMapper turns them into Core records by hand.

internal sealed record AdoBuildDto(
    int Id,
    string? BuildNumber,
    string? Status,
    string? Result,
    string? SourceBranch,
    DateTimeOffset? QueueTime,
    DateTimeOffset? StartTime,
    DateTimeOffset? FinishTime,
    AdoDefinitionDto? Definition);

internal sealed record AdoDefinitionDto(int Id, string? Name);

internal sealed record AdoBuildListDto(int Count, List<AdoBuildDto>? Value);

internal sealed record AdoTimelineDto(List<AdoTimelineRecordDto>? Records);

internal sealed record AdoTimelineRecordDto(
    Guid Id,
    Guid? ParentId,
    string? Type,
    string? Name,
    string? Identifier,
    string? State,
    string? Result,
    int? Order,
    DateTimeOffset? StartTime,
    DateTimeOffset? FinishTime);
