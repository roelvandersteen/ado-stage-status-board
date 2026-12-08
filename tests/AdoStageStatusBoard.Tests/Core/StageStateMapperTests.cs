using AdoStageStatusBoard.Core.Models;
using AdoStageStatusBoard.Core.Stages;

namespace AdoStageStatusBoard.Tests.Core;

public sealed class StageStateMapperTests
{
    [Theory, InlineData(TimelineRecordResult.Succeeded, StageState.Succeeded),
     InlineData(TimelineRecordResult.SucceededWithIssues, StageState.SucceededWithIssues), InlineData(TimelineRecordResult.Failed, StageState.Failed),
     InlineData(TimelineRecordResult.Canceled, StageState.Canceled), InlineData(TimelineRecordResult.Abandoned, StageState.Canceled),
     InlineData(TimelineRecordResult.Skipped, StageState.Skipped), InlineData(null, StageState.Skipped)]
    public void Evaluate_CompletedStage_MapsResult(TimelineRecordResult? result, StageState expected)
    {
        // Arrange
        var timeline = new TimelineBuilder();
        timeline.Stage("Stg-WE", state: TimelineRecordState.Completed, result: result);

        // Act
        StageEvaluation evaluation = StageStateMapper.Evaluate(timeline.Records, DeploymentEnvironment.Stg, Region.WE);

        // Assert
        Assert.Equal(expected, evaluation.State);
    }

    [Theory, InlineData(TimelineRecordState.Pending, StageState.NotStarted), InlineData(TimelineRecordState.InProgress, StageState.Running)]
    public void Evaluate_UnfinishedStageWithoutApproval_MapsState(TimelineRecordState state, StageState expected)
    {
        // Arrange
        var timeline = new TimelineBuilder();
        timeline.Stage("Beta-CN3", state: state);

        // Act
        StageEvaluation evaluation = StageStateMapper.Evaluate(timeline.Records, DeploymentEnvironment.Beta, Region.CN3);

        // Assert
        Assert.Equal(expected, evaluation.State);
    }

    [Theory, InlineData(TimelineRecordState.Pending), InlineData(TimelineRecordState.InProgress)]
    public void Evaluate_ApprovalInProgress_ReturnsWaitingForApproval(TimelineRecordState stageState)
    {
        // Arrange
        var timeline = new TimelineBuilder();
        TimelineRecord stage = timeline.Stage("Prd-WE", state: stageState);
        timeline.Approval(stage, TimelineRecordState.InProgress);

        // Act
        StageEvaluation evaluation = StageStateMapper.Evaluate(timeline.Records, DeploymentEnvironment.Prd, Region.WE);

        // Assert
        Assert.Equal(StageState.WaitingForApproval, evaluation.State);
    }

    [Fact]
    public void Evaluate_ApprovalCompletedAndStageRunning_ReturnsRunning()
    {
        // Arrange
        var timeline = new TimelineBuilder();
        TimelineRecord stage = timeline.Stage("Prd-WE", state: TimelineRecordState.InProgress);
        timeline.Approval(stage, TimelineRecordState.Completed);

        // Act
        StageEvaluation evaluation = StageStateMapper.Evaluate(timeline.Records, DeploymentEnvironment.Prd, Region.WE);

        // Assert
        Assert.Equal(StageState.Running, evaluation.State);
    }

    [Fact]
    public void Evaluate_ApprovalOnOtherStage_DoesNotAffectStage()
    {
        // Arrange
        var timeline = new TimelineBuilder();
        TimelineRecord other = timeline.Stage("Prd-CUS");
        timeline.Approval(other, TimelineRecordState.InProgress);
        timeline.Stage("Prd-WE");

        // Act
        StageEvaluation evaluation = StageStateMapper.Evaluate(timeline.Records, DeploymentEnvironment.Prd, Region.WE);

        // Assert
        Assert.Equal(StageState.NotStarted, evaluation.State);
    }

    [Fact]
    public void Evaluate_NoMatchingStage_ReturnsStageNotFound()
    {
        // Arrange
        var timeline = new TimelineBuilder();
        timeline.Stage("Dev-WE");

        // Act
        StageEvaluation evaluation = StageStateMapper.Evaluate(timeline.Records, DeploymentEnvironment.Lt, Region.WE);

        // Assert
        Assert.Equal(StageState.StageNotFound, evaluation.State);
        Assert.Null(evaluation.Stage);
    }
}
