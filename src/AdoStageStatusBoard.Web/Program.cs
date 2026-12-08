using AdoStageStatusBoard.Web.Ado;
using System.Text.Json;
using System.Text.Json.Serialization;
using AdoStageStatusBoard.Web.Endpoints;
using AdoStageStatusBoard.Web.Refresh;
using AdoStageStatusBoard.Web.Security;
using AdoStageStatusBoard.Web.Tls;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Serilog;

namespace AdoStageStatusBoard.Web;

public sealed class Program
{
    private const string SecretsDirectory = "/run/secrets";
    private const string PatSetting = $"{AzureDevOpsOptions.SectionName}:{nameof(AzureDevOpsOptions.Pat)}";

    private Program() { }

    public static async Task Main(string[] args)
    {
        // Only for failures while starting up; the host gets its own logger below.
        Log.Logger = new LoggerConfiguration().WriteTo.Console().CreateLogger();

        try
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

            // Container secrets: a file /run/secrets/AzureDevOps__Pat becomes AzureDevOps:Pat.
            builder.Configuration.AddKeyPerFile(SecretsDirectory, optional: true, reloadOnChange: false);

            // preserveStaticLogger: each host owns its logger, so several hosts in one process (tests) do not
            // fight over the static one.
            builder.Services.AddSerilog(
                (services, configuration) => configuration
                    .ReadFrom.Configuration(builder.Configuration)
                    .ReadFrom.Services(services)
                    .Enrich.FromLogContext(),
                preserveStaticLogger: true);

            builder.Services.AddHealthChecks();
            builder.Services.AddAdoClient(builder.Configuration);
            builder.Services.AddRunRefresh();
            builder.Services.ConfigureHttpJsonOptions(options =>
                options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));

            WebApplication app = builder.Build();
            app.Services.GetRequiredService<TrustStoreInspector>().LogTrustConfiguration();
            if (AdoServiceCollectionExtensions.DescribePatProblem(app.Configuration[PatSetting]) is { } patProblem)
            {
                app.Logger.LogWarning("The Azure DevOps personal access token ({Setting}) {Problem}; Azure DevOps will reject it.", PatSetting, patProblem);
            }


            if (!app.Environment.IsDevelopment())
            {
                app.UseHsts();
            }

            app.UseMiddleware<SecurityHeadersMiddleware>();
            app.UseSerilogRequestLogging();
            app.UseDefaultFiles();
            app.UseStaticFiles();

            // Live: the process answers. Ready: Azure DevOps accepts the token over a trusted TLS connection.
            app.MapHealthChecks(BoardPaths.HealthLive, new HealthCheckOptions { Predicate = _ => false });
            app.MapHealthChecks(BoardPaths.HealthReady,
                new HealthCheckOptions { Predicate = check => check.Tags.Contains(AdoConnectionHealthCheck.ReadyTag) });
            app.MapBoardEndpoints();

            await app.RunAsync();
        }
        catch (Exception exception) when (exception is not HostAbortedException)
        {
            Log.Fatal(exception, "Host terminated unexpectedly");
            throw;
        }
        finally
        {
            await Log.CloseAndFlushAsync();
        }
    }
}
