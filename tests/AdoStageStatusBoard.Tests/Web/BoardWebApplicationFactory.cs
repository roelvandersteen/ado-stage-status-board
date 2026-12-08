using AdoStageStatusBoard.Web;
using AdoStageStatusBoard.Web.Ado;
using AdoStageStatusBoard.Web.Refresh;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;

namespace AdoStageStatusBoard.Tests.Web;

/// <summary>Boots the real host with a dummy personal access token and a substituted Azure DevOps client.</summary>
public class BoardWebApplicationFactory : WebApplicationFactory<Program>
{
    /// <summary>Stands in for Azure DevOps in every test using this factory.</summary>
    public IAdoClient AdoClient { get; } = Substitute.For<IAdoClient>();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");

        // UseSetting rather than ConfigureAppConfiguration: Program validates the token while registering services,
        // before app configuration sources added by the factory are applied.
        builder.UseSetting("AzureDevOps:Pat", "test-pat");
        builder.UseSetting("Serilog:MinimumLevel:Default", "Warning");

        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(AdoClient);

            // Tests drive refreshes through RefreshScheduler.RefreshDueAsync, so the background loop must not race them.
            services.RemoveAll<IHostedService>(descriptor =>
                descriptor.ImplementationFactory?.Method.DeclaringType?.Assembly == typeof(RefreshScheduler).Assembly);
        });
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
