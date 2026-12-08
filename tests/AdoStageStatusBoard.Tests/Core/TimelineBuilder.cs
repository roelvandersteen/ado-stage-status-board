using AdoStageStatusBoard.Core.Models;

namespace AdoStageStatusBoard.Tests.Core;

/// <summary>Builds timelines the way Azure DevOps nests them: stage → checkpoint → approval.</summary>
internal sealed class TimelineBuilder
{
    private readonly List<TimelineRecord> _records = [];

    public IReadOnlyCollection<TimelineRecord> Records => _records;

    public TimelineRecord Approval(TimelineRecord stage, TimelineRecordState state)
    {
        var checkpoint = new TimelineRecord(Guid.NewGuid(), stage.Id, "Checkpoint", "Checkpoint", null, state, null, null, null, null);
        var approval = new TimelineRecord(Guid.NewGuid(),
            checkpoint.Id,
            TimelineRecordTypes.Approval,
            "Checkpoint.Approval",
            null,
            state,
            null,
            null,
            null,
            null);
        _records.Add(checkpoint);
        _records.Add(approval);
        return approval;
    }

    public TimelineRecord Job(TimelineRecord stage, string name)
    {
        var job = new TimelineRecord(Guid.NewGuid(), stage.Id, "Job", name, name, TimelineRecordState.Pending, null, null, null, null);
        _records.Add(job);
        return job;
    }

    public TimelineRecord Stage(string name, string? identifier = null, TimelineRecordState state = TimelineRecordState.Pending,
        TimelineRecordResult? result = null)
    {
        var stage = new TimelineRecord(Guid.NewGuid(),
            null,
            TimelineRecordTypes.Stage,
            name,
            identifier,
            state,
            result,
            _records.Count + 1,
            null,
            null);
        _records.Add(stage);
        return stage;
    }
}
