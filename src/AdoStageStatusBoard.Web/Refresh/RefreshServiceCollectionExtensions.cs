namespace AdoStageStatusBoard.Web.Refresh;

internal static class RefreshServiceCollectionExtensions
{
    public static IServiceCollection AddRunRefresh(this IServiceCollection services)
    {
        services.AddSingleton<RunTracker>();
        services.AddScoped<RunRefresher>();
        services.AddSingleton<RefreshScheduler>();
        services.AddHostedService(provider => provider.GetRequiredService<RefreshScheduler>());
        return services;
    }
}
