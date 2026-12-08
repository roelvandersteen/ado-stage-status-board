using AdoStageStatusBoard.Core.Models;

namespace AdoStageStatusBoard.Core.Stages;

/// <summary>Turns a build timeline into the tile state for an environment and region.</summary>
public static class StageStateMapper
{
    public static StageEvaluation Evaluate(IReadOnlyCollection<TimelineRecord> records, DeploymentEnvironment environment, Region region)
    {
        TimelineRecord? stage = StageMatcher.Find(records, environment, region);
        return new StageEvaluation(stage is null ? StageState.StageNotFound : Map(stage, records), stage);
    }

    /// <summary>
    ///     Maps a stage record to a tile state. A stage that is not completed but has an approval in progress
    ///     anywhere below it (stage → checkpoint → approval) is waiting for approval.
    /// </summary>
    public static StageState Map(TimelineRecord stage, IReadOnlyCollection<TimelineRecord> records)
    {
        if (stage.State == TimelineRecordState.Completed)
        {
            return MapResult(stage.Result);
        }

        if (HasApprovalInProgress(stage, records))
        {
            return StageState.WaitingForApproval;
        }

        return stage.State == TimelineRecordState.InProgress ? StageState.Running : StageState.NotStarted;
    }

    private static bool HasApprovalInProgress(TimelineRecord stage, IReadOnlyCollection<TimelineRecord> records)
    {
        var children = records.ToLookup(record => record.ParentId);
        var pending = new Stack<Guid>([stage.Id]);
        var visited = new HashSet<Guid>();

        while (pending.TryPop(out Guid parentId))
        {
            if (!visited.Add(parentId))
            {
                continue;
            }

            foreach (TimelineRecord child in children[parentId])
            {
                if (child is { Type: TimelineRecordTypes.Approval, State: TimelineRecordState.InProgress })
                {
                    return true;
                }

                pending.Push(child.Id);
            }
        }

        return false;
    }

    /// <summary>A completed record without a result never ran to an outcome, which the board shows as skipped.</summary>
    private static StageState MapResult(TimelineRecordResult? result)
    {
        return result switch
        {
            TimelineRecordResult.Succeeded => StageState.Succeeded,
            TimelineRecordResult.SucceededWithIssues => StageState.SucceededWithIssues,
            TimelineRecordResult.Failed => StageState.Failed,
            TimelineRecordResult.Canceled or TimelineRecordResult.Abandoned => StageState.Canceled,
            _ => StageState.Skipped
        };
    }
}
