using System.Net;
using AdoStageStatusBoard.Core.Models;
using AdoStageStatusBoard.Web.Ado;
using AdoStageStatusBoard.Web.Refresh;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using static AdoStageStatusBoard.Tests.Web.Refresh.RefreshTestData;

namespace AdoStageStatusBoard.Tests.Web.Refresh;

public sealed class RunRefresherTests
{
    public RunRefresherTests()
    {
        _rateLimits = new AdoRateLimitTracker(_time);
        _refresher = new RunRefresher(_client, _rateLimits, _time, NullLogger<RunRefresher>.Instance);
        _client.GetTimelineAsync(Arg.Any<RunReference>(), Arg.Any<CancellationToken>()).Returns([Stage("Dev-WE", TimelineRecordState.InProgress)]);
    }

    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-12-03T10:00:00Z"));
    private readonly IAdoClient _client = Substitute.For<IAdoClient>();
    private readonly AdoRateLimitTracker _rateLimits;
    private readonly RunRefresher _refresher;

    [Theory, InlineData(HttpStatusCode.NotFound), InlineData(HttpStatusCode.Forbidden)]
    public void NextInterval_PermanentError_IsSlow(HttpStatusCode statusCode)
    {
        // Act & Assert
        Assert.Equal(RunRefresher.PermanentErrorInterval,
            RunRefresher.NextInterval(null, new RunError("x", statusCode, DateTimeOffset.UnixEpoch, false)));
    }

    private TrackedRun Tracked(AdoReference reference)
    {
        return new TrackedRun(reference, _time.GetUtcNow()) { InFlight = true };
    }

    private void AssertNextRefreshAround(TrackedRun run, TimeSpan expected)
    {
        TimeSpan actual = run.NextRefreshAt - _time.GetUtcNow();
        Assert.InRange(actual, expected * (1 - RunRefresher.Jitter), expected * (1 + RunRefresher.Jitter));
    }

    [Fact]
    public void NextInterval_CompletedRun_IsSlowest()
    {
        // Arrange
        var snapshot = new RunSnapshot(Run,
            Info(1, RunStatus.Completed),
            [Stage("Dev-WE", TimelineRecordState.Completed, TimelineRecordResult.Succeeded)],
            DateTimeOffset.UnixEpoch);

        // Act & Assert
        Assert.Equal(RunRefresher.CompletedInterval, RunRefresher.NextInterval(snapshot, null));
    }

    [Fact]
    public void NextInterval_RunInProgressWithoutRunningStage_Waits()
    {
        // Arrange
        var snapshot = new RunSnapshot(Run,
            Info(1, RunStatus.InProgress),
            [Stage("Dev-WE", TimelineRecordState.Completed, TimelineRecordResult.Succeeded), Stage("Prd-WE", TimelineRecordState.Pending)],
            DateTimeOffset.UnixEpoch);

        // Act & Assert
        Assert.Equal(RunRefresher.WaitingInterval, RunRefresher.NextInterval(snapshot, null));
    }

    [Fact]
    public async Task RefreshAsync_AdoFailsAfterEarlierSuccess_KeepsStaleSnapshotAndReportsError()
    {
        // Arrange
        _client.GetRunAsync(Run, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Info(1234, RunStatus.InProgress)),
                Task.FromException<RunInfo>(new AdoRequestException("Boom", HttpStatusCode.BadGateway)));
        TrackedRun run = Tracked(Run);
        await _refresher.RefreshAsync(run, TestContext.Current.CancellationToken);

        // Act
        await _refresher.RefreshAsync(run, TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(run.Snapshot);
        Assert.Equal("Boom", run.Error!.Message);
        Assert.False(run.InFlight);
        AssertNextRefreshAround(run, RunRefresher.ErrorInterval);
    }

    [Fact]
    public async Task RefreshAsync_ConnectionProblem_MarksErrorAsConnectionProblem()
    {
        // Arrange
        _client.GetRunAsync(Run, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<RunInfo>(new AdoRequestException("rejected", HttpStatusCode.Unauthorized)
            {
                ConnectionProblem = AdoConnectionProblem.PatRejected
            }));
        TrackedRun run = Tracked(Run);

        // Act
        await _refresher.RefreshAsync(run, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(run.Error!.IsConnectionProblem);
    }

    [Fact]
    public async Task RefreshAsync_PipelineAfterResolveInterval_PicksUpNewerRun()
    {
        // Arrange
        _client.GetLatestMainRunAsync(Pipeline, Arg.Any<CancellationToken>())
            .Returns(Info(1240, RunStatus.InProgress), Info(1250, RunStatus.NotStarted));
        TrackedRun run = Tracked(Pipeline);
        await _refresher.RefreshAsync(run, TestContext.Current.CancellationToken);
        _time.Advance(RunRefresher.ResolveInterval);

        // Act
        await _refresher.RefreshAsync(run, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(1250, run.Snapshot!.Run.BuildId);
    }

    [Fact]
    public async Task RefreshAsync_PipelineFirstTime_ResolvesLatestMainRunWithoutExtraRunCall()
    {
        // Arrange
        _client.GetLatestMainRunAsync(Pipeline, Arg.Any<CancellationToken>()).Returns(Info(1240, RunStatus.InProgress));
        TrackedRun run = Tracked(Pipeline);

        // Act
        await _refresher.RefreshAsync(run, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new RunReference(Collection, "Payments", 1240), run.Snapshot!.Run);
        await _client.DidNotReceive().GetRunAsync(Arg.Any<RunReference>(), Arg.Any<CancellationToken>());
        await _client.Received(1).GetTimelineAsync(new RunReference(Collection, "Payments", 1240), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RefreshAsync_PipelineWithinResolveInterval_RefreshesKnownRun()
    {
        // Arrange
        _client.GetLatestMainRunAsync(Pipeline, Arg.Any<CancellationToken>()).Returns(Info(1240, RunStatus.InProgress));
        _client.GetRunAsync(Arg.Any<RunReference>(), Arg.Any<CancellationToken>()).Returns(Info(1240, RunStatus.InProgress));
        TrackedRun run = Tracked(Pipeline);
        await _refresher.RefreshAsync(run, TestContext.Current.CancellationToken);
        _time.Advance(TimeSpan.FromSeconds(30));

        // Act
        await _refresher.RefreshAsync(run, TestContext.Current.CancellationToken);

        // Assert
        await _client.Received(1).GetLatestMainRunAsync(Pipeline, Arg.Any<CancellationToken>());
        await _client.Received(1).GetRunAsync(new RunReference(Collection, "Payments", 1240), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RefreshAsync_PipelineWithoutMainRun_ReportsError()
    {
        // Arrange
        _client.GetLatestMainRunAsync(Pipeline, Arg.Any<CancellationToken>()).Returns((RunInfo?)null);
        TrackedRun run = Tracked(Pipeline);

        // Act
        await _refresher.RefreshAsync(run, TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(run.Snapshot);
        Assert.Equal(RunRefresher.NoMainRunMessage, run.Error!.Message);
    }

    [Fact]
    public async Task RefreshAsync_Run_StoresSnapshotAndClearsInFlight()
    {
        // Arrange
        _client.GetRunAsync(Run, Arg.Any<CancellationToken>()).Returns(Info(1234, RunStatus.InProgress));
        TrackedRun run = Tracked(Run);

        // Act
        await _refresher.RefreshAsync(run, TestContext.Current.CancellationToken);

        // Assert
        Assert.False(run.InFlight);
        Assert.Null(run.Error);
        Assert.NotNull(run.Snapshot);
        Assert.Equal(1234, run.Snapshot.Info.BuildId);
        Assert.Single(run.Snapshot.Records);
        AssertNextRefreshAround(run, RunRefresher.ActiveInterval);
    }

    [Fact]
    public async Task RefreshAsync_UnexpectedException_ReportsGenericError()
    {
        // Arrange
        _client.GetRunAsync(Run, Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("secret detail"));
        TrackedRun run = Tracked(Run);

        // Act
        await _refresher.RefreshAsync(run, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(RunRefresher.UnexpectedErrorMessage, run.Error!.Message);
    }

    [Fact]
    public async Task RefreshAsync_UserSlowedDown_ScalesInterval()
    {
        // Arrange
        _client.GetRunAsync(Run, Arg.Any<CancellationToken>()).Returns(Info(1234, RunStatus.InProgress));
        var pressure = new HttpResponseMessage(HttpStatusCode.OK);
        pressure.Headers.TryAddWithoutValidation("X-RateLimit-Delay", "1");
        _rateLimits.Record(pressure);
        TrackedRun run = Tracked(Run);

        // Act
        await _refresher.RefreshAsync(run, TestContext.Current.CancellationToken);

        // Assert
        AssertNextRefreshAround(run, RunRefresher.ActiveInterval * 2);
    }
}
