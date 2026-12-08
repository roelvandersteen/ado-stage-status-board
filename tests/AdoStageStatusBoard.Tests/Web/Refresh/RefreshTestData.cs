using AdoStageStatusBoard.Core.Models;

namespace AdoStageStatusBoard.Tests.Web.Refresh;

internal static class RefreshTestData
{
    public static readonly Uri Collection = new("https://dev.azure.com/contoso/");
    public static readonly RunReference Run = new(Collection, "Payments", 1234);
    public static readonly PipelineReference Pipeline = new(Collection, "Payments", 42);

    public static RunInfo Info(int buildId, RunStatus status)
    {
        return new RunInfo(buildId, $"2026.{buildId}", 42, "payments-api", "refs/heads/main", status, null, null, null, null);
    }

    public static TimelineRecord Stage(string name, TimelineRecordState state, TimelineRecordResult? result = null)
    {
        return new TimelineRecord(Guid.NewGuid(), null, TimelineRecordTypes.Stage, name, null, state, result, 1, null, null);
    }
}
