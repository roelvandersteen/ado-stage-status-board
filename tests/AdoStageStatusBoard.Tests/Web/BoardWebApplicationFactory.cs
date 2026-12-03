using System.Security.Claims;
using System.Text.Encodings.Web;
using AdoStageStatusBoard.Web;
using AdoStageStatusBoard.Web.Ado;
using AdoStageStatusBoard.Web.Refresh;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using NSubstitute;

namespace AdoStageStatusBoard.Tests.Web;

/// <summary>
/// Boots the real host with dummy Entra settings. OpenID Connect metadata is static, so challenges never reach the
/// network. Requests carrying <see cref="TestUserHeader" /> are authenticated as that user by a test scheme; all others
/// go through the real cookie / OpenID Connect pipeline.
/// </summary>
public class BoardWebApplicationFactory : WebApplicationFactory<Program>
{
    public const string TestUserHeader = "X-Test-User";
    public const string AuthorizationEndpoint = "https://login.example.test/tenant/oauth2/v2.0/authorize";
    public const string TenantId = "11111111-1111-1111-1111-111111111111";

    private const string TestScheme = "Test";
    private const string SmartScheme = "TestOrCookie";

    /// <summary>Stands in for Azure DevOps in every test using this factory.</summary>
    public IAdoClient AdoClient { get; } = Substitute.For<IAdoClient>();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        // UseSetting rather than ConfigureAppConfiguration: Program validates the Entra settings while registering
        // services, before app configuration sources added by the factory are applied.
        builder.UseSetting("AzureAd:TenantId", TenantId);
        builder.UseSetting("AzureAd:ClientId", "22222222-2222-2222-2222-222222222222");
        builder.UseSetting("AzureAd:ClientSecret", "test-secret");
        builder.UseSetting("Serilog:MinimumLevel:Default", "Warning");

        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(AdoClient);

            // Tests drive refreshes through RefreshScheduler.RefreshDueAsync, so the background loop must not race them.
            services.RemoveAll<IHostedService>(descriptor =>
                descriptor.ImplementationFactory?.Method.DeclaringType?.Assembly == typeof(RefreshScheduler).Assembly);

            services.AddAuthentication()
                .AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>(TestScheme, _ => { })
                .AddPolicyScheme(SmartScheme, null, options => options.ForwardDefaultSelector = context =>
                    context.Request.Headers.ContainsKey(TestUserHeader) ? TestScheme : Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationDefaults.AuthenticationScheme);

            services.PostConfigure<AuthenticationOptions>(options => options.DefaultAuthenticateScheme = SmartScheme);

            services.PostConfigure<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme, options =>
            {
                var configuration = new OpenIdConnectConfiguration
                {
                    Issuer = $"https://login.example.test/{TenantId}/v2.0",
                    AuthorizationEndpoint = AuthorizationEndpoint,
                    TokenEndpoint = "https://login.example.test/tenant/oauth2/v2.0/token",
                    EndSessionEndpoint = "https://login.example.test/tenant/oauth2/v2.0/logout"
                };
                options.Configuration = configuration;
                options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
            });
        });
    }

    private sealed class TestAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(TestUserHeader, out var user))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var identity = new ClaimsIdentity(
            [
                new Claim("name", user.ToString()),
                new Claim("oid", $"oid-{user}"),
                new Claim("tid", TenantId)
            ], TestScheme, "name", "roles");
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), TestScheme)));
        }
    }
}

internal static class ServiceCollectionTestExtensions
{
    public static void RemoveAll<T>(this IServiceCollection services, Func<ServiceDescriptor, bool> predicate)
    {
        foreach (ServiceDescriptor descriptor in services.Where(descriptor => descriptor.ServiceType == typeof(T) && predicate(descriptor)).ToList())
        {
            services.Remove(descriptor);
        }
    }
}
