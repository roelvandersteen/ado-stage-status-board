using System.Net;
using AdoStageStatusBoard.Core.Models;
using AdoStageStatusBoard.Web.Ado;
using AdoStageStatusBoard.Web.Refresh;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using static AdoStageStatusBoard.Tests.Web.Refresh.RefreshTestData;

namespace AdoStageStatusBoard.Tests.Web.Refresh;

public sealed class RefreshSchedulerTests
{
    public RefreshSchedulerTests()
    {
        _tracker = new RunTracker(_time);
        _rateLimits = new AdoRateLimitTracker(_time);
        _monitor = new AdoConnectionMonitor(_time, NullLogger<AdoConnectionMonitor>.Instance);

        ServiceProvider services = new ServiceCollection().AddSingleton<TimeProvider>(_time)
            .AddSingleton(_rateLimits)
            .AddSingleton(_client)
            .AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance)
            .AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
            .AddScoped<RunRefresher>()
            .BuildServiceProvider();

        _scheduler = new RefreshScheduler(_tracker,
            _rateLimits,
            _monitor,
            services.GetRequiredService<IServiceScopeFactory>(),
            _time,
            NullLogger<RefreshScheduler>.Instance);

        _client.GetRunAsync(Arg.Any<RunReference>(), Arg.Any<CancellationToken>()).Returns(Info(1234, RunStatus.InProgress));
        _client.GetTimelineAsync(Arg.Any<RunReference>(), Arg.Any<CancellationToken>()).Returns([]);
    }

    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-12-03T10:00:00Z"));
    private readonly IAdoClient _client = Substitute.For<IAdoClient>();
    private readonly RunTracker _tracker;
    private readonly AdoRateLimitTracker _rateLimits;
    private readonly AdoConnectionMonitor _monitor;
    private readonly RefreshScheduler _scheduler;

    [Fact]
    public async Task RefreshDueAsync_ConnectionProblemAtRetry_RefreshesOneRunToTestEvenIfNotDue()
    {
        // Arrange
        _tracker.Track([Run, new RunReference(Collection, "Payments", 5678)]);
        await _scheduler.RefreshDueAsync(TestContext.Current.CancellationToken);
        _client.ClearReceivedCalls();
        _monitor.RecordFailure(AdoConnectionProblem.PatRejected, "rejected", null);
        _time.Advance(AdoConnectionMonitor.InitialRetryDelay);

        // Act
        await _scheduler.RefreshDueAsync(TestContext.Current.CancellationToken);

        // Assert
        await _client.Received(1).GetRunAsync(Arg.Any<RunReference>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RefreshDueAsync_ConnectionProblemBeforeRetry_RefreshesNothing()
    {
        // Arrange
        _tracker.Track([Run]);
        _monitor.RecordFailure(AdoConnectionProblem.PatRejected, "rejected", null);

        // Act
        await _scheduler.RefreshDueAsync(TestContext.Current.CancellationToken);

        // Assert
        await _client.DidNotReceive().GetRunAsync(Arg.Any<RunReference>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RefreshDueAsync_ConnectionRecovered_RefreshesEveryRunAtOnce()
    {
        // Arrange
        var other = new RunReference(Collection, "Payments", 5678);
        _tracker.Track([Run, other]);
        await _scheduler.RefreshDueAsync(TestContext.Current.CancellationToken);
        _monitor.RecordFailure(AdoConnectionProblem.TlsFailed, "untrusted", null);
        await _scheduler.RefreshDueAsync(TestContext.Current.CancellationToken);
        _monitor.RecordSuccess();
        _client.ClearReceivedCalls();

        // Act
        await _scheduler.RefreshDueAsync(TestContext.Current.CancellationToken);

        // Assert
        await _client.Received(1).GetRunAsync(Run, Arg.Any<CancellationToken>());
        await _client.Received(1).GetRunAsync(other, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RefreshDueAsync_PausedByRetryAfter_RefreshesNothing()
    {
        // Arrange
        _tracker.Track([Run]);
        var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        response.Headers.TryAddWithoutValidation("Retry-After", "30");
        _rateLimits.Record(response);

        // Act
        await _scheduler.RefreshDueAsync(TestContext.Current.CancellationToken);

        // Assert
        await _client.DidNotReceive().GetRunAsync(Arg.Any<RunReference>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RefreshDueAsync_RefreshedRun_IsNotDueAgainUntilInterval()
    {
        // Arrange
        _tracker.Track([Run]);
        await _scheduler.RefreshDueAsync(TestContext.Current.CancellationToken);

        // Act
        await _scheduler.RefreshDueAsync(TestContext.Current.CancellationToken);

        // Assert
        await _client.Received(1).GetRunAsync(Run, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RefreshDueAsync_TrackedRuns_RefreshesEach()
    {
        // Arrange
        var other = new RunReference(Collection, "Payments", 5678);
        _tracker.Track([Run, other]);
        _tracker.Track([Run]);

        // Act
        await _scheduler.RefreshDueAsync(TestContext.Current.CancellationToken);

        // Assert
        await _client.Received(1).GetRunAsync(Run, Arg.Any<CancellationToken>());
        await _client.Received(1).GetRunAsync(other, Arg.Any<CancellationToken>());
        Assert.All(_tracker.Track([Run, other]), view => Assert.NotNull(view.Snapshot));
    }
}
