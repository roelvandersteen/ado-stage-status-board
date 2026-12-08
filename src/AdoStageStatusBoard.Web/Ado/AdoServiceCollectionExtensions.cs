using AdoStageStatusBoard.Web.Tls;

namespace AdoStageStatusBoard.Web.Ado;

internal static class AdoServiceCollectionExtensions
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Registers the Azure DevOps client, authenticated with the configured personal access token.</summary>
    public static IServiceCollection AddAdoClient(this IServiceCollection services, IConfiguration configuration)
    {
        IConfigurationSection section = configuration.GetSection(AzureDevOpsOptions.SectionName);
        ValidateConfiguration(section);

        services.Configure<AzureDevOpsOptions>(section);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<AdoRateLimitTracker>();
        services.AddSingleton<AdoConnectionMonitor>();
        services.AddHealthChecks().AddCheck<AdoConnectionHealthCheck>(AdoConnectionHealthCheck.Name, tags: [AdoConnectionHealthCheck.ReadyTag]);
        services.AddSingleton<TlsDiagnostics>();
        services.AddSingleton<TrustStoreInspector>();
        services.AddTransient<PatAuthenticationHandler>();
        services.AddHttpClient<IAdoClient, AdoClient>(client =>
            {
                client.Timeout = RequestTimeout;
                client.DefaultRequestHeaders.Accept.ParseAdd(AdoClient.JsonMediaType);
                client.DefaultRequestHeaders.UserAgent.ParseAdd("ado-stage-status-board");
            })
            .ConfigurePrimaryHttpMessageHandler(provider => new SocketsHttpHandler
            {
                SslOptions = { RemoteCertificateValidationCallback = provider.GetRequiredService<TlsDiagnostics>().ValidateServerCertificate }
            })
            .AddHttpMessageHandler<PatAuthenticationHandler>();
        return services;
    }

    /// <summary>Fails at startup, with a pointer to the docs, instead of at the first refresh.</summary>
    internal static void ValidateConfiguration(IConfigurationSection azureDevOps)
    {
        if (string.IsNullOrWhiteSpace(azureDevOps[nameof(AzureDevOpsOptions.Pat)]))
        {
            throw new InvalidOperationException(
                $"No Azure DevOps personal access token configured ({AzureDevOpsOptions.SectionName}:{nameof(AzureDevOpsOptions.Pat)}). See docs/running.md.");
        }
    }

    /// <summary>
    /// Why the token cannot be valid, without revealing anything about it; null when it looks fine. A token never
    /// contains whitespace: a trailing line break usually comes from how the secret file was written.
    /// </summary>
    internal static string? DescribePatProblem(string? pat)
    {
        if (string.IsNullOrEmpty(pat))
        {
            return null;
        }

        if (pat.Trim() != pat)
        {
            return "starts or ends with whitespace or a line break";
        }

        return pat.Any(character => char.IsWhiteSpace(character) || char.IsControl(character)) ? "contains whitespace or control characters" : null;
    }
}
