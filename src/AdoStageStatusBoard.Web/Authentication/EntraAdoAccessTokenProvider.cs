using System.Net;
using AdoStageStatusBoard.Web.Ado;
using Microsoft.Extensions.Options;
using Microsoft.Identity.Web;

namespace AdoStageStatusBoard.Web.Authentication;

/// <summary>
/// Gets the signed-in user's Azure DevOps token from the server-side MSAL cache (refreshing it when needed).
/// Works outside a request too, because the caller carries the user's principal.
/// </summary>
internal sealed class EntraAdoAccessTokenProvider(ITokenAcquisition tokenAcquisition, IOptions<AzureDevOpsOptions> options) : IAdoAccessTokenProvider
{
    internal const string SignInRequiredMessage = "Sign in again to refresh your Azure DevOps access.";

    public async Task<string> GetAccessTokenAsync(AdoCaller caller, CancellationToken cancellationToken)
    {
        try
        {
            return await tokenAcquisition.GetAccessTokenForUserAsync([options.Value.Scope], user: caller.Principal,
                tokenAcquisitionOptions: new TokenAcquisitionOptions { CancellationToken = cancellationToken });
        }
        catch (MicrosoftIdentityWebChallengeUserException exception)
        {
            // No usable token in the cache (e.g. after an app restart): only an interactive sign-in can fix this.
            throw new AdoRequestException(SignInRequiredMessage, HttpStatusCode.Unauthorized, exception);
        }
    }
}
