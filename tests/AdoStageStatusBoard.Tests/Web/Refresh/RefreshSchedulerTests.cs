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
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-12-03T10:00:00Z"));
    private readonly IAdoClient _client = Substitute.For<IAdoClient>();
    private readonly RunTracker _tracker;
    private readonly AdoRateLimitTracker _rateLimits;
    private readonly RefreshScheduler _scheduler;

    public RefreshSchedulerTests()
    {
        _tracker = new RunTracker(_time);
        _rateLimits = new AdoRateLimitTracker(_time);

        ServiceProvider services = new ServiceCollection()
            .AddSingleton<TimeProvider>(_time)
            .AddSingleton(_rateLimits)
            .AddSingleton(_client)
            .AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance)
            .AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
            .AddScoped<RunRefresher>()
            .BuildServiceProvider();

        _scheduler = new RefreshScheduler(_tracker, _rateLimits, services.GetRequiredService<IServiceScopeFactory>(), _time,
            NullLogger<RefreshScheduler>.Instance);

        _client.GetRunAsync(Arg.Any<AdoCaller>(), Arg.Any<RunReference>(), Arg.Any<CancellationToken>()).Returns(Info(1234, RunStatus.InProgress));
        _client.GetTimelineAsync(Arg.Any<AdoCaller>(), Arg.Any<RunReference>(), Arg.Any<CancellationToken>()).Returns([]);
    }

    [Fact]
    public async Task RefreshDueAsync_TrackedRuns_RefreshesEachWithItsOwnCaller()
    {
        // Arrange
        _tracker.Track(Alice, [Run]);
        _tracker.Track(Bob, [Run]);

        // Act
        await _scheduler.RefreshDueAsync(TestContext.Current.CancellationToken);

        // Assert
        await _client.Received(1).GetRunAsync(Alice, Run, Arg.Any<CancellationToken>());
        await _client.Received(1).GetRunAsync(Bob, Run, Arg.Any<CancellationToken>());
        Assert.All(_tracker.Track(Alice, [Run]), view => Assert.NotNull(view.Snapshot));
    }

    [Fact]
    public async Task RefreshDueAsync_UserPausedByRetryAfter_IsSkipped()
    {
        // Arrange
        _tracker.Track(Alice, [Run]);
        var response = new HttpResponseMessage(System.Net.HttpStatusCode.TooManyRequests);
        response.Headers.TryAddWithoutValidation("Retry-After", "30");
        _rateLimits.Record(Alice.Key, response);

        // Act
        await _scheduler.RefreshDueAsync(TestContext.Current.CancellationToken);

        // Assert
        await _client.DidNotReceive().GetRunAsync(Arg.Any<AdoCaller>(), Arg.Any<RunReference>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RefreshDueAsync_RefreshedRun_IsNotDueAgainUntilInterval()
    {
        // Arrange
        _tracker.Track(Alice, [Run]);
        await _scheduler.RefreshDueAsync(TestContext.Current.CancellationToken);

        // Act
        await _scheduler.RefreshDueAsync(TestContext.Current.CancellationToken);

        // Assert
        await _client.Received(1).GetRunAsync(Alice, Run, Arg.Any<CancellationToken>());
    }
}
