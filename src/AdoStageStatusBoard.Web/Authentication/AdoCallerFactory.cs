using System.Security.Claims;
using AdoStageStatusBoard.Web.Ado;
using Microsoft.Identity.Web;

namespace AdoStageStatusBoard.Web.Authentication;

internal static class AdoCallerFactory
{
    /// <summary>
    /// Builds the caller for a signed-in user. The key combines tenant and object id, which are stable and unique per
    /// Entra user; it partitions both the run cache and the rate-limit state.
    /// </summary>
    public static AdoCaller FromPrincipal(ClaimsPrincipal principal)
    {
        string objectId = principal.GetObjectId() ?? throw new InvalidOperationException("The signed-in user has no object id claim.");
        string tenantId = principal.GetTenantId() ?? throw new InvalidOperationException("The signed-in user has no tenant id claim.");
        return new AdoCaller($"{tenantId}/{objectId}", principal);
    }
}
