using System.Net;
using AdoStageStatusBoard.Web.Ado;
using Microsoft.Extensions.Time.Testing;

namespace AdoStageStatusBoard.Tests.Web.Ado;

public sealed class AdoRateLimitTrackerTests
{
    public AdoRateLimitTrackerTests()
    {
        _tracker = new AdoRateLimitTracker(_time);
    }

    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-12-03T10:00:00Z"));
    private readonly AdoRateLimitTracker _tracker;

    private static HttpResponseMessage Response(HttpStatusCode statusCode, params (string Name, string Value)[] headers)
    {
        var response = new HttpResponseMessage(statusCode);
        foreach (var (name, value) in headers)
        {
            response.Headers.TryAddWithoutValidation(name, value);
        }

        return response;
    }

    [Fact]
    public void GetStatus_NoPressureForFullWindow_ResetsSlowdown()
    {
        // Arrange
        _tracker.Record(Response(HttpStatusCode.OK, ("X-RateLimit-Delay", "1")));

        // Act
        _time.Advance(AdoRateLimitTracker.Window);

        // Assert
        Assert.Same(AdoThrottleStatus.None, _tracker.GetStatus());
    }

    [Fact]
    public void GetStatus_NoResponsesRecorded_ReturnsNone()
    {
        // Act & Assert
        Assert.Same(AdoThrottleStatus.None, _tracker.GetStatus());
    }

    [Fact]
    public void GetStatus_PauseElapsed_NoLongerPaused()
    {
        // Arrange
        _tracker.Record(Response(HttpStatusCode.OK, ("Retry-After", "10")));

        // Act
        _time.Advance(TimeSpan.FromSeconds(11));

        // Assert
        Assert.Null(_tracker.GetStatus().PausedUntil);
    }

    [Fact]
    public void IsThrottled_WhilePaused_ReturnsTrue()
    {
        // Act
        _tracker.Record(Response(HttpStatusCode.TooManyRequests, ("Retry-After", "60")));

        // Assert
        Assert.True(_tracker.GetStatus().IsThrottled(_time.GetUtcNow()));
    }

    [Fact]
    public void Record_HealthyRemaining_KeepsNone()
    {
        // Act
        _tracker.Record(Response(HttpStatusCode.OK, ("X-RateLimit-Remaining", "150"), ("X-RateLimit-Limit", "200")));

        // Assert
        Assert.Same(AdoThrottleStatus.None, _tracker.GetStatus());
    }

    [Fact]
    public void Record_LowRemaining_SlowsDownByAtLeastTwo()
    {
        // Act
        _tracker.Record(Response(HttpStatusCode.OK, ("X-RateLimit-Remaining", "40"), ("X-RateLimit-Limit", "200")));

        // Assert
        Assert.Equal(2, _tracker.GetStatus().SlowdownFactor);
    }

    [Fact]
    public void Record_RepeatedDelayHeader_DoublesSlowdownUpToMaximum()
    {
        // Act
        var factors = new List<double>();
        for (var i = 0; i < 5; i++)
        {
            _tracker.Record(Response(HttpStatusCode.OK, ("X-RateLimit-Delay", "0.250"), ("X-RateLimit-Resource", "Core:ATCPU")));
            factors.Add(_tracker.GetStatus().SlowdownFactor);
        }

        // Assert
        Assert.Equal([2, 4, 8, 8, 8], factors);
        Assert.Equal("Core:ATCPU", _tracker.GetStatus().Resource);
    }

    [Fact]
    public void Record_ResponseWithoutRateLimitHeaders_KeepsNone()
    {
        // Act
        _tracker.Record(new HttpResponseMessage(HttpStatusCode.OK));

        // Assert
        Assert.Same(AdoThrottleStatus.None, _tracker.GetStatus());
    }

    [Fact]
    public void Record_RetryAfterSeconds_PausesUntilThen()
    {
        // Arrange
        HttpResponseMessage response = Response(HttpStatusCode.OK, ("Retry-After", "45"));

        // Act
        _tracker.Record(response);

        // Assert
        Assert.Equal(_time.GetUtcNow().AddSeconds(45), _tracker.GetStatus().PausedUntil);
    }

    [Fact]
    public void Record_TooManyRequestsWithoutRetryAfter_PausesForDefault()
    {
        // Act
        _tracker.Record(Response(HttpStatusCode.TooManyRequests));

        // Assert
        AdoThrottleStatus status = _tracker.GetStatus();
        Assert.Equal(_time.GetUtcNow() + AdoRateLimitTracker.DefaultPause, status.PausedUntil);
        Assert.Equal(2, status.SlowdownFactor);
    }
}
