namespace AdoStageStatusBoard.Web.Ado;

internal static class AdoServiceCollectionExtensions
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Registers the Azure DevOps client. An <see cref="IAdoAccessTokenProvider" /> must be registered separately.</summary>
    public static IServiceCollection AddAdoClient(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<AdoRateLimitTracker>();
        services.AddHttpClient<IAdoClient, AdoClient>(client =>
        {
            client.Timeout = RequestTimeout;
            client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
            client.DefaultRequestHeaders.UserAgent.ParseAdd("ado-stage-status-board");
        });
        return services;
    }
}
