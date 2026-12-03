using AdoStageStatusBoard.Web.Ado;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Identity.Web;

namespace AdoStageStatusBoard.Web.Authentication;

internal static class AuthenticationServiceCollectionExtensions
{
    private const string AzureAdSectionName = "AzureAd";
    private static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(10);

    /// <summary>
    /// Entra ID sign-in (authorization-code flow) with the user's Azure DevOps tokens kept in the server-side token
    /// cache. The browser only ever receives the session cookie. Every endpoint requires a signed-in user unless it
    /// opts out explicitly.
    /// </summary>
    public static IServiceCollection AddBoardAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        ValidateEntraConfiguration(configuration.GetSection(AzureAdSectionName));

        var azureDevOps = configuration.GetSection(AzureDevOpsOptions.SectionName).Get<AzureDevOpsOptions>() ?? new AzureDevOpsOptions();
        services.Configure<AzureDevOpsOptions>(configuration.GetSection(AzureDevOpsOptions.SectionName));

        services.AddAuthentication(OpenIdConnectDefaults.AuthenticationScheme)
            .AddMicrosoftIdentityWebApp(configuration.GetSection(AzureAdSectionName))
            .EnableTokenAcquisitionToCallDownstreamApi([azureDevOps.Scope])
            .AddInMemoryTokenCaches();

        services.Configure<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme, options =>
        {
            options.Cookie.Name = "board.session";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.ExpireTimeSpan = SessionLifetime;
            options.SlidingExpiration = true;
        });

        services.Configure<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme, options =>
        {
            // API calls from the board page get a 401 instead of a redirect to the sign-in page, which fetch() cannot follow.
            Func<RedirectContext, Task> next = options.Events.OnRedirectToIdentityProvider;
            options.Events.OnRedirectToIdentityProvider = context =>
            {
                if (context.Request.Path.StartsWithSegments(BoardPaths.Api))
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    context.HandleResponse();
                    return Task.CompletedTask;
                }

                return next(context);
            };
        });

        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        services.AddScoped<IAdoAccessTokenProvider, EntraAdoAccessTokenProvider>();
        return services;
    }

    /// <summary>Fails at startup, with a pointer to the docs, instead of at the first sign-in.</summary>
    internal static void ValidateEntraConfiguration(IConfigurationSection azureAd)
    {
        var missing = new List<string>();
        foreach (string key in new[] { "TenantId", "ClientId" })
        {
            if (string.IsNullOrWhiteSpace(azureAd[key]))
            {
                missing.Add($"{AzureAdSectionName}:{key}");
            }
        }

        if (string.IsNullOrWhiteSpace(azureAd["ClientSecret"]) && !azureAd.GetSection("ClientCredentials").GetChildren().Any())
        {
            missing.Add($"{AzureAdSectionName}:ClientSecret (or {AzureAdSectionName}:ClientCredentials)");
        }

        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                $"Entra ID sign-in is not configured; missing {string.Join(", ", missing)}. See docs/running.md.");
        }
    }
}
