namespace AdoStageStatusBoard.Web.Ado;

/// <summary>How the refresh schedule for one user should be held back.</summary>
/// <param name="PausedUntil">No calls for this user before this moment (from <c>Retry-After</c> or a 429).</param>
/// <param name="SlowdownFactor">Multiplier for refresh intervals; 1 when Azure DevOps reports no pressure.</param>
/// <param name="Resource">The <c>X-RateLimit-Resource</c> last reported, for display only.</param>
public sealed record AdoThrottleStatus(DateTimeOffset? PausedUntil, double SlowdownFactor, string? Resource)
{
    public static AdoThrottleStatus None { get; } = new(null, 1, null);

    public bool IsThrottled(DateTimeOffset now) => PausedUntil > now || SlowdownFactor > 1;
}
