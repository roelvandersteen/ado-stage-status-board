namespace AdoStageStatusBoard.Web.Ado;

/// <summary>A failure that affects every call to Azure DevOps, not one run.</summary>
public enum AdoConnectionProblem
{
    PatRejected,
    TlsFailed
}

/// <summary>Azure DevOps cannot be used at all until the problem is fixed.</summary>
/// <param name="Message">Safe to show to the user.</param>
/// <param name="Since">When the problem was first seen.</param>
/// <param name="RetryAt">No refreshes before this moment; then one run is refreshed to test the connection.</param>
public sealed record AdoConnectionStatus(AdoConnectionProblem Problem, string Message, DateTimeOffset Since, DateTimeOffset RetryAt);

/// <summary>
///     Tracks whether Azure DevOps can be reached with the board's credentials at all. A rejected personal access token
///     or a failed TLS handshake pauses all refreshes, with backoff, instead of every run failing on its own schedule.
///     Only state changes are logged. Any other answer from Azure DevOps proves the connection works again.
/// </summary>
public sealed class AdoConnectionMonitor(TimeProvider timeProvider, ILogger<AdoConnectionMonitor> logger)
{
    internal static readonly TimeSpan InitialRetryDelay = TimeSpan.FromSeconds(30);
    internal static readonly TimeSpan MaxRetryDelay = TimeSpan.FromMinutes(5);

    private readonly Lock _sync = new();
    private int _failures;
    private AdoConnectionStatus? _status;

    public AdoConnectionStatus? GetStatus()
    {
        lock (_sync)
        {
            return _status;
        }
    }

    /// <param name="problem">The type of connection problem that occurred.</param>
    /// <param name="message">Safe to show to the user.</param>
    /// <param name="detail">Extra information for the log only, such as Azure DevOps' own error text.</param>
    public void RecordFailure(AdoConnectionProblem problem, string message, string? detail)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();

        lock (_sync)
        {
            if (_status is not null && _status.Problem == problem)
            {
                // A request that was already in flight when the problem was first seen: it says nothing new.
                if (now < _status.RetryAt)
                {
                    return;
                }

                _failures++;
                _status = _status with { RetryAt = now + RetryDelay(_failures) };
                logger.LogDebug("Azure DevOps still fails ({Problem}); next attempt at {RetryAt:u}", problem, _status.RetryAt);
                return;
            }

            _failures = 1;
            _status = new AdoConnectionStatus(problem, message, now, now + RetryDelay(_failures));
            logger.LogWarning("Azure DevOps cannot be used: {Message}{Detail} Refreshes are paused; next attempt at {RetryAt:u}.",
                message,
                detail is null ? string.Empty : $" Azure DevOps says: {detail}.",
                _status.RetryAt);
        }
    }

    public void RecordSuccess()
    {
        DateTimeOffset now = timeProvider.GetUtcNow();

        lock (_sync)
        {
            if (_status is null)
            {
                return;
            }

            logger.LogInformation("Azure DevOps can be used again ({Problem} resolved after {Duration}).",
                _status.Problem,
                (now - _status.Since).ToString(@"hh\:mm\:ss"));
            _status = null;
            _failures = 0;
        }
    }

    internal static TimeSpan RetryDelay(int failures)
    {
        var seconds = InitialRetryDelay.TotalSeconds * Math.Pow(2, Math.Min(failures - 1, 16));
        return TimeSpan.FromSeconds(Math.Min(seconds, MaxRetryDelay.TotalSeconds));
    }
}
