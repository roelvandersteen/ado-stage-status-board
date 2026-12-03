using System.Security.Claims;

namespace AdoStageStatusBoard.Web.Ado;

/// <summary>
/// The signed-in user an Azure DevOps call is made for. Every call uses this user's own token, and rate-limit
/// state is tracked per <see cref="Key" />, matching how Azure DevOps meters usage per identity.
/// </summary>
/// <param name="Key">Stable per-user key (tenant id and object id).</param>
/// <param name="Principal">The user's principal, used to acquire their token from the server-side cache.</param>
public sealed record AdoCaller(string Key, ClaimsPrincipal Principal);
