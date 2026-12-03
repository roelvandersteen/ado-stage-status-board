using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Identity.Web;

namespace AdoStageStatusBoard.Web.Endpoints;

internal static class AccountEndpoints
{
    /// <summary>The signed-in user and the anti-forgery token the page sends back on state-changing requests.</summary>
    internal sealed record MeResponse(string Name, string AntiforgeryToken);

    public static IEndpointRouteBuilder MapAccountEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(BoardPaths.Api + "/me", (HttpContext context, IAntiforgery antiforgery) =>
        {
            AntiforgeryTokenSet tokens = antiforgery.GetAndStoreTokens(context);
            ClaimsPrincipal user = context.User;
            return TypedResults.Ok(new MeResponse(user.GetDisplayName() ?? user.Identity?.Name ?? string.Empty, tokens.RequestToken!));
        });

        // Always goes to Entra, also for a user who still has a session cookie: that is how an expired or lost token
        // cache entry is refilled. Entra's own session usually makes this a silent round trip.
        endpoints.MapGet(BoardPaths.SignIn, (string? returnUrl) =>
                TypedResults.Challenge(new AuthenticationProperties { RedirectUri = IsLocal(returnUrl) ? returnUrl : "/" },
                    [OpenIdConnectDefaults.AuthenticationScheme]))
            .AllowAnonymous();

        endpoints.MapPost(BoardPaths.SignOut, async Task<IResult> (HttpContext context, IAntiforgery antiforgery) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context))
            {
                return TypedResults.BadRequest();
            }

            return TypedResults.SignOut(new AuthenticationProperties { RedirectUri = "/" },
                [CookieAuthenticationDefaults.AuthenticationScheme, OpenIdConnectDefaults.AuthenticationScheme]);
        });

        return endpoints;
    }

    /// <summary>Only same-site relative paths are followed after sign-in, so the endpoint cannot be used as an open redirect.</summary>
    internal static bool IsLocal(string? url) =>
        !string.IsNullOrEmpty(url) && url[0] == '/' && (url.Length == 1 || (url[1] != '/' && url[1] != '\\'));
}
