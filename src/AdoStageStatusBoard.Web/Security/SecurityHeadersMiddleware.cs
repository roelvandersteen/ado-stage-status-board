namespace AdoStageStatusBoard.Web.Security;

/// <summary>
/// Security headers on every response. The page uses no inline script or style, so the policy only allows this origin;
/// the board talks to its own API, never directly to Azure DevOps. Forms may additionally post to (or be redirected to)
/// the Entra sign-in host, which sign-out needs.
/// </summary>
internal sealed class SecurityHeadersMiddleware(RequestDelegate next, IConfiguration configuration)
{
    private const string DefaultIdentityInstance = "https://login.microsoftonline.com/";

    private readonly string _contentSecurityPolicy = BuildContentSecurityPolicy(configuration["AzureAd:Instance"]);

    internal static string BuildContentSecurityPolicy(string? identityInstance)
    {
        string identityOrigin = new Uri(string.IsNullOrWhiteSpace(identityInstance) ? DefaultIdentityInstance : identityInstance).GetLeftPart(UriPartial.Authority);
        return "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; "
               + $"object-src 'none'; base-uri 'self'; form-action 'self' {identityOrigin}; frame-ancestors 'none'";
    }

    public Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(() =>
        {
            IHeaderDictionary headers = context.Response.Headers;
            headers.ContentSecurityPolicy = _contentSecurityPolicy;
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            headers["Cross-Origin-Opener-Policy"] = "same-origin";
            return Task.CompletedTask;
        });

        return next(context);
    }
}
