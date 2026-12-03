using System.Collections.Concurrent;
using System.Globalization;
using System.Net;

namespace AdoStageStatusBoard.Web.Ado;

/// <summary>
/// Tracks Azure DevOps rate-limit headers per user and turns them into an <see cref="AdoThrottleStatus" />.
/// <list type="bullet">
///   <item><c>Retry-After</c> (or a 429 without it) pauses the user's calls.</item>
///   <item><c>X-RateLimit-Delay</c> means requests are already being delayed: the slowdown doubles, up to <see cref="MaxSlowdown" />.</item>
///   <item><c>X-RateLimit-Remaining</c> below a quarter of <c>X-RateLimit-Limit</c> slows down by at least 2.</item>
/// </list>
/// Pressure is forgotten once Azure DevOps has reported none for a full five-minute rate-limit window.
/// </summary>
public sealed class AdoRateLimitTracker(TimeProvider timeProvider)
{
    internal const string RetryAfterHeader = "Retry-After";
    internal const string DelayHeader = "X-RateLimit-Delay";
    internal const string LimitHeader = "X-RateLimit-Limit";
    internal const string RemainingHeader = "X-RateLimit-Remaining";
    internal const string ResourceHeader = "X-RateLimit-Resource";

    internal const double MaxSlowdown = 8;
    internal static readonly TimeSpan Window = TimeSpan.FromMinutes(5);
    internal static readonly TimeSpan DefaultPause = TimeSpan.FromMinutes(1);

    private const double LowRemainingFraction = 0.25;

    private readonly ConcurrentDictionary<string, UserState> _users = new();

    public AdoThrottleStatus GetStatus(string userKey)
    {
        if (!_users.TryGetValue(userKey, out UserState? state))
        {
            return AdoThrottleStatus.None;
        }

        lock (state)
        {
            DateTimeOffset now = timeProvider.GetUtcNow();
            DateTimeOffset? pausedUntil = state.PausedUntil > now ? state.PausedUntil : null;
            bool underPressure = state.LastPressureAt is { } last && now - last < Window;
            double slowdown = underPressure ? state.Slowdown : 1;
            return pausedUntil is null && slowdown <= 1 ? AdoThrottleStatus.None : new AdoThrottleStatus(pausedUntil, slowdown, state.Resource);
        }
    }

    public void Record(string userKey, HttpResponseMessage response)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        TimeSpan? retryAfter = GetRetryAfter(response, now);
        bool delayed = response.Headers.Contains(DelayHeader);
        bool lowRemaining = IsRemainingLow(response);
        bool tooMany = response.StatusCode == HttpStatusCode.TooManyRequests;

        if (retryAfter is null && !delayed && !lowRemaining && !tooMany)
        {
            return;
        }

        UserState state = _users.GetOrAdd(userKey, _ => new UserState());

        lock (state)
        {
            bool stillUnderPressure = state.LastPressureAt is { } last && now - last < Window;
            double slowdown = stillUnderPressure ? state.Slowdown : 1;

            if (delayed || tooMany)
            {
                slowdown = Math.Min(Math.Max(slowdown, 1) * 2, MaxSlowdown);
            }

            if (lowRemaining)
            {
                slowdown = Math.Max(slowdown, 2);
            }

            if (retryAfter is not null || tooMany)
            {
                DateTimeOffset until = now + (retryAfter ?? DefaultPause);
                state.PausedUntil = state.PausedUntil > until ? state.PausedUntil : until;
            }

            state.Slowdown = slowdown;
            state.LastPressureAt = now;
            state.Resource = GetHeader(response, ResourceHeader) ?? state.Resource;
        }
    }

    private static TimeSpan? GetRetryAfter(HttpResponseMessage response, DateTimeOffset now)
    {
        if (response.Headers.RetryAfter is not { } retryAfter)
        {
            return null;
        }

        if (retryAfter.Delta is { } delta)
        {
            return delta;
        }

        return retryAfter.Date is { } date && date > now ? date - now : TimeSpan.Zero;
    }

    private static bool IsRemainingLow(HttpResponseMessage response)
    {
        return TryGetNumber(response, RemainingHeader, out double remaining)
               && TryGetNumber(response, LimitHeader, out double limit)
               && limit > 0
               && remaining < limit * LowRemainingFraction;
    }

    private static bool TryGetNumber(HttpResponseMessage response, string header, out double value)
    {
        value = 0;
        return GetHeader(response, header) is { } raw && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private static string? GetHeader(HttpResponseMessage response, string header) =>
        response.Headers.TryGetValues(header, out IEnumerable<string>? values) ? values.FirstOrDefault() : null;

    private sealed class UserState
    {
        public DateTimeOffset? PausedUntil { get; set; }

        public double Slowdown { get; set; } = 1;

        public DateTimeOffset? LastPressureAt { get; set; }

        public string? Resource { get; set; }
    }
}
