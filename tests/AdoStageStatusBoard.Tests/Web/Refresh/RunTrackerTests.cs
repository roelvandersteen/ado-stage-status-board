using AdoStageStatusBoard.Core.Models;
using AdoStageStatusBoard.Web.Refresh;
using Microsoft.Extensions.Time.Testing;
using static AdoStageStatusBoard.Tests.Web.Refresh.RefreshTestData;

namespace AdoStageStatusBoard.Tests.Web.Refresh;

public sealed class RunTrackerTests
{
    public RunTrackerTests()
    {
        _tracker = new RunTracker(_time);
    }

    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-12-03T10:00:00Z"));
    private readonly RunTracker _tracker;

    [Fact]
    public void MakeAllDue_RunScheduledLater_IsDueNow()
    {
        // Arrange
        _tracker.Track([Run]);
        TrackedRun run = Assert.Single(_tracker.TakeDue());
        run.InFlight = false;
        run.NextRefreshAt = _time.GetUtcNow().AddMinutes(5);

        // Act
        _tracker.MakeAllDue();

        // Assert
        Assert.Same(run, Assert.Single(_tracker.TakeDue()));
    }

    [Fact]
    public void TakeDue_NextRefreshInFuture_IsNotDue()
    {
        // Arrange
        _tracker.Track([Run]);
        TrackedRun run = Assert.Single(_tracker.TakeDue());
        run.InFlight = false;
        run.NextRefreshAt = _time.GetUtcNow().AddSeconds(20);

        // Act
        var due = _tracker.TakeDue();

        // Assert
        Assert.Empty(due);
    }

    [Fact]
    public void TakeDue_RunInFlight_IsNotTakenTwice()
    {
        // Arrange
        _tracker.Track([Run]);
        _tracker.TakeDue();

        // Act
        var due = _tracker.TakeDue();

        // Assert
        Assert.Empty(due);
    }

    [Fact]
    public void TakeDue_RunNotRequestedForIdleTimeout_IsEvicted()
    {
        // Arrange
        _tracker.Track([Run]);
        _time.Advance(RunTracker.IdleTimeout);

        // Act
        var due = _tracker.TakeDue();

        // Assert
        Assert.Empty(due);
        Assert.Equal(0, _tracker.Count);
    }

    [Fact]
    public void TakeNext_OnlyRunInFlight_ReturnsNull()
    {
        // Arrange
        _tracker.Track([Run]);
        _tracker.TakeDue();

        // Act & Assert
        Assert.Null(_tracker.TakeNext());
    }

    [Fact]
    public void TakeNext_RunNotYetDue_ClaimsIt()
    {
        // Arrange
        _tracker.Track([Run]);
        TrackedRun run = Assert.Single(_tracker.TakeDue());
        run.InFlight = false;
        run.NextRefreshAt = _time.GetUtcNow().AddMinutes(5);

        // Act
        TrackedRun? next = _tracker.TakeNext();

        // Assert
        Assert.Same(run, next);
        Assert.True(run.InFlight);
    }

    [Fact]
    public void Track_AfterRefresh_ReturnsSnapshot()
    {
        // Arrange
        _tracker.Track([Run]);
        TrackedRun run = Assert.Single(_tracker.TakeDue());
        run.Snapshot = new RunSnapshot(Run, Info(1234, RunStatus.Completed), [], _time.GetUtcNow());

        // Act
        TrackedRunView view = Assert.Single(_tracker.Track([Run]));

        // Assert
        Assert.Same(run.Snapshot, view.Snapshot);
    }

    [Fact]
    public void Track_AtCapacity_ReportsErrorForNewRunsOnly()
    {
        // Arrange
        var runs = Enumerable.Range(1, RunTracker.MaxRuns).Select(id => new RunReference(Collection, "Payments", id)).ToArray();
        _tracker.Track(runs);

        // Act
        var views = _tracker.Track([runs[0], new RunReference(Collection, "Payments", 9999)]);

        // Assert
        Assert.Null(views[0].Error);
        Assert.Equal(RunTracker.CapacityMessage, views[1].Error!.Message);
        Assert.Equal(RunTracker.MaxRuns, _tracker.Count);
    }

    [Fact]
    public void Track_NewRun_IsDueImmediately()
    {
        // Arrange
        _tracker.Track([Run]);

        // Act
        var due = _tracker.TakeDue();

        // Assert
        TrackedRun run = Assert.Single(due);
        Assert.True(run.InFlight);
        Assert.Equal(Run, run.Reference);
    }

    [Fact]
    public void Track_RequestedAgain_ResetsIdleTimer()
    {
        // Arrange
        _tracker.Track([Run]);
        _time.Advance(RunTracker.IdleTimeout - TimeSpan.FromSeconds(1));
        _tracker.Track([Run]);
        _time.Advance(TimeSpan.FromSeconds(2));

        // Act
        var due = _tracker.TakeDue();

        // Assert
        Assert.Single(due);
    }

    [Fact]
    public void Track_SameRunFromTwoBoards_SharesOneEntry()
    {
        // Arrange
        _tracker.Track([Run]);
        _tracker.Track([Run, Pipeline]);

        // Act
        var due = _tracker.TakeDue();

        // Assert
        Assert.Equal(2, due.Count);
        Assert.Equal(2, _tracker.Count);
    }
}
