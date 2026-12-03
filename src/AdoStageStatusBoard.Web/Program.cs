using AdoStageStatusBoard.Web.Ado;
using AdoStageStatusBoard.Web.Authentication;
using System.Text.Json;
using System.Text.Json.Serialization;
using AdoStageStatusBoard.Web.Endpoints;
using AdoStageStatusBoard.Web.Refresh;
using AdoStageStatusBoard.Web.Security;
using Microsoft.AspNetCore.HttpOverrides;
using Serilog;

namespace AdoStageStatusBoard.Web;

public sealed class Program
{
    private const string SecretsDirectory = "/run/secrets";

    private Program() { }

    public static async Task Main(string[] args)
    {
        // Only for failures while starting up; the host gets its own logger below.
        Log.Logger = new LoggerConfiguration().WriteTo.Console().CreateLogger();

        try
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

            // Container secrets: a file /run/secrets/AzureAd__ClientSecret becomes AzureAd:ClientSecret.
            builder.Configuration.AddKeyPerFile(SecretsDirectory, optional: true, reloadOnChange: false);

            // preserveStaticLogger: each host owns its logger, so several hosts in one process (tests) do not
            // fight over the static one.
            builder.Services.AddSerilog(
                (services, configuration) => configuration
                    .ReadFrom.Configuration(builder.Configuration)
                    .ReadFrom.Services(services)
                    .Enrich.FromLogContext(),
                preserveStaticLogger: true);

            builder.Services.Configure<ForwardedHeadersOptions>(options =>
                options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto);
            builder.Services.AddHealthChecks();
            builder.Services.AddAntiforgery(options =>
            {
                options.HeaderName = "X-CSRF-TOKEN";
                options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            });
            builder.Services.AddBoardDataProtection(builder.Configuration);
            builder.Services.AddBoardAuthentication(builder.Configuration);
            builder.Services.AddAdoClient();
            builder.Services.AddRunRefresh();
            builder.Services.ConfigureHttpJsonOptions(options =>
                options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));

            WebApplication app = builder.Build();

            app.UseForwardedHeaders();

            if (!app.Environment.IsDevelopment())
            {
                app.UseHsts();
            }

            app.UseMiddleware<SecurityHeadersMiddleware>();
            app.UseSerilogRequestLogging();
            app.UseAuthentication();
            app.UseAuthorization();

            // After authorization, so the fallback policy also protects the static board page.
            app.UseDefaultFiles();
            app.UseStaticFiles();

            app.MapHealthChecks(BoardPaths.HealthLive).AllowAnonymous();
            app.MapAccountEndpoints();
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
