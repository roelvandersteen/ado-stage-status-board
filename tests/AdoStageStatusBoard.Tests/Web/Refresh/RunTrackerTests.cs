using AdoStageStatusBoard.Core.Models;
using AdoStageStatusBoard.Web.Refresh;
using Microsoft.Extensions.Time.Testing;
using static AdoStageStatusBoard.Tests.Web.Refresh.RefreshTestData;

namespace AdoStageStatusBoard.Tests.Web.Refresh;

public sealed class RunTrackerTests
{
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-12-03T10:00:00Z"));
    private readonly RunTracker _tracker;

    public RunTrackerTests()
    {
        _tracker = new RunTracker(_time);
    }

    [Fact]
    public void Track_NewRun_IsDueImmediately()
    {
        // Arrange
        _tracker.Track(Alice, [Run]);

        // Act
        IReadOnlyList<TrackedRun> due = _tracker.TakeDue(_ => false);

        // Assert
        TrackedRun run = Assert.Single(due);
        Assert.True(run.InFlight);
        Assert.Equal(Alice.Key, run.UserKey);
    }

    [Fact]
    public void Track_SameRunForTwoUsers_KeepsSeparateEntries()
    {
        // Arrange
        _tracker.Track(Alice, [Run]);
        _tracker.Track(Bob, [Run]);

        // Act
        IReadOnlyList<TrackedRun> due = _tracker.TakeDue(_ => false);

        // Assert
        Assert.Equal(2, due.Count);
        Assert.Equal([Alice.Key, Bob.Key], due.Select(run => run.UserKey).Order());
    }

    [Fact]
    public void Track_OtherUsersSnapshot_IsNeverReturned()
    {
        // Arrange
        _tracker.Track(Alice, [Run]);
        TrackedRun aliceRun = Assert.Single(_tracker.TakeDue(_ => false));
        aliceRun.Snapshot = new RunSnapshot(Run, Info(1234, RunStatus.Completed), [], _time.GetUtcNow());

        // Act
        TrackedRunView bobView = Assert.Single(_tracker.Track(Bob, [Run]));

        // Assert
        Assert.Null(bobView.Snapshot);
    }

    [Fact]
    public void TakeDue_RunInFlight_IsNotTakenTwice()
    {
        // Arrange
        _tracker.Track(Alice, [Run]);
        _tracker.TakeDue(_ => false);

        // Act
        IReadOnlyList<TrackedRun> due = _tracker.TakeDue(_ => false);

        // Assert
        Assert.Empty(due);
    }

    [Fact]
    public void TakeDue_NextRefreshInFuture_IsNotDue()
    {
        // Arrange
        _tracker.Track(Alice, [Run]);
        TrackedRun run = Assert.Single(_tracker.TakeDue(_ => false));
        run.InFlight = false;
        run.NextRefreshAt = _time.GetUtcNow().AddSeconds(20);

        // Act
        IReadOnlyList<TrackedRun> due = _tracker.TakeDue(_ => false);

        // Assert
        Assert.Empty(due);
    }

    [Fact]
    public void TakeDue_UserPaused_SkipsOnlyThatUser()
    {
        // Arrange
        _tracker.Track(Alice, [Run]);
        _tracker.Track(Bob, [Run]);

        // Act
        IReadOnlyList<TrackedRun> due = _tracker.TakeDue(user => user == Alice.Key);

        // Assert
        Assert.Equal(Bob.Key, Assert.Single(due).UserKey);
    }

    [Fact]
    public void TakeDue_RunNotRequestedForIdleTimeout_IsEvicted()
    {
        // Arrange
        _tracker.Track(Alice, [Run]);
        _time.Advance(RunTracker.IdleTimeout);

        // Act
        IReadOnlyList<TrackedRun> due = _tracker.TakeDue(_ => false);

        // Assert
        Assert.Empty(due);
        Assert.Equal(0, _tracker.Count);
    }

    [Fact]
    public void Track_RequestedAgain_ResetsIdleTimer()
    {
        // Arrange
        _tracker.Track(Alice, [Run]);
        _time.Advance(RunTracker.IdleTimeout - TimeSpan.FromSeconds(1));
        _tracker.Track(Alice, [Run]);
        _time.Advance(TimeSpan.FromSeconds(2));

        // Act
        IReadOnlyList<TrackedRun> due = _tracker.TakeDue(_ => false);

        // Assert
        Assert.Single(due);
    }
}
