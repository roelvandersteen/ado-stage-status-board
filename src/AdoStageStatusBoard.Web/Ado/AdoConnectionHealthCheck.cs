using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace AdoStageStatusBoard.Web.Ado;

/// <summary>Readiness: unhealthy while Azure DevOps rejects the token or the TLS connection fails.</summary>
internal sealed class AdoConnectionHealthCheck(AdoConnectionMonitor monitor) : IHealthCheck
{
    internal const string Name = "azure-devops";
    internal const string ReadyTag = "ready";

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken)
    {
        return Task.FromResult(monitor.GetStatus() is { } status ? HealthCheckResult.Unhealthy(status.Message) : HealthCheckResult.Healthy());
    }
}
