using AdoStageStatusBoard.Web.Ado;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AdoStageStatusBoard.Tests.Web.Ado;

public sealed class AdoConnectionMonitorTests
{
    public AdoConnectionMonitorTests()
    {
        _monitor = new AdoConnectionMonitor(_time, NullLogger<AdoConnectionMonitor>.Instance);
    }

    private static readonly DateTimeOffset Start = new(2026, 12, 8, 10, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(Start);
    private readonly AdoConnectionMonitor _monitor;

    [Theory, InlineData(1, 30), InlineData(2, 60), InlineData(3, 120), InlineData(4, 240), InlineData(5, 300), InlineData(100, 300)]
    public void RetryDelay_Failures_DoublesUpToMaximum(int failures, int expectedSeconds)
    {
        // Act
        TimeSpan delay = AdoConnectionMonitor.RetryDelay(failures);

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), delay);
    }

    [Fact]
    public void GetStatus_NothingRecorded_ReturnsNull()
    {
        // Act & Assert
        Assert.Null(_monitor.GetStatus());
    }

    [Fact]
    public void RecordFailure_FirstFailure_PausesForInitialDelay()
    {
        // Act
        _monitor.RecordFailure(AdoConnectionProblem.PatRejected, "rejected", "TF400813");

        // Assert
        var status = Assert.IsType<AdoConnectionStatus>(_monitor.GetStatus());
        Assert.Equal(AdoConnectionProblem.PatRejected, status.Problem);
        Assert.Equal("rejected", status.Message);
        Assert.Equal(Start, status.Since);
        Assert.Equal(Start + AdoConnectionMonitor.InitialRetryDelay, status.RetryAt);
    }

    [Fact]
    public void RecordFailure_OtherProblem_StartsOver()
    {
        // Arrange
        _monitor.RecordFailure(AdoConnectionProblem.TlsFailed, "untrusted", null);
        _time.Advance(TimeSpan.FromSeconds(5));

        // Act
        _monitor.RecordFailure(AdoConnectionProblem.PatRejected, "rejected", null);

        // Assert
        AdoConnectionStatus status = _monitor.GetStatus()!;
        Assert.Equal(AdoConnectionProblem.PatRejected, status.Problem);
        Assert.Equal(_time.GetUtcNow(), status.Since);
    }

    [Fact]
    public void RecordFailure_SameProblemAtRetry_DoublesDelayAndKeepsSince()
    {
        // Arrange
        _monitor.RecordFailure(AdoConnectionProblem.PatRejected, "rejected", null);
        _time.Advance(AdoConnectionMonitor.InitialRetryDelay);

        // Act
        _monitor.RecordFailure(AdoConnectionProblem.PatRejected, "rejected", null);

        // Assert
        AdoConnectionStatus status = _monitor.GetStatus()!;
        Assert.Equal(Start, status.Since);
        Assert.Equal(_time.GetUtcNow() + AdoConnectionMonitor.InitialRetryDelay * 2, status.RetryAt);
    }

    [Fact]
    public void RecordFailure_SameProblemBeforeRetry_DoesNotBackOffFurther()
    {
        // Arrange
        _monitor.RecordFailure(AdoConnectionProblem.PatRejected, "rejected", null);
        _time.Advance(TimeSpan.FromSeconds(5));

        // Act
        _monitor.RecordFailure(AdoConnectionProblem.PatRejected, "rejected", null);

        // Assert
        Assert.Equal(Start + AdoConnectionMonitor.InitialRetryDelay, _monitor.GetStatus()!.RetryAt);
    }

    [Fact]
    public void RecordSuccess_AfterFailure_ClearsStatus()
    {
        // Arrange
        _monitor.RecordFailure(AdoConnectionProblem.TlsFailed, "untrusted", null);

        // Act
        _monitor.RecordSuccess();

        // Assert
        Assert.Null(_monitor.GetStatus());
    }
}
