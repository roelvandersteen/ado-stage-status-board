using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AdoStageStatusBoard.Core.Models;
using AdoStageStatusBoard.Web.Tls;

namespace AdoStageStatusBoard.Web.Ado;

/// <summary>
/// Azure DevOps Build REST client. Authentication is added by <see cref="PatAuthenticationHandler" />. Every response
/// feeds its rate-limit headers to <see cref="AdoRateLimitTracker" />. It never retries: the refresh scheduler decides
/// when to call again.
/// </summary>
public sealed class AdoClient(HttpClient httpClient, AdoRateLimitTracker rateLimitTracker, TlsDiagnostics tlsDiagnostics, ILogger<AdoClient> logger)
    : IAdoClient
{
    internal const string ApiVersion = "api-version=7.1";
    internal const string MainBranch = "refs/heads/main";
    internal const string PatRejectedMessage = "Azure DevOps rejected the personal access token: it may have expired or lack the Build (Read) scope.";
    internal const string UnreachableMessage = "Azure DevOps could not be reached.";
    internal const string TlsFailedMessage =
        "The secure connection to Azure DevOps failed, most likely because its certificate is not trusted. Behind a TLS-inspecting proxy? See docs/running.md.";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<RunInfo> GetRunAsync(RunReference run, CancellationToken cancellationToken)
    {
        var uri = new Uri(run.ProjectUri, $"_apis/build/builds/{run.BuildId}?{ApiVersion}");
        AdoBuildDto? dto = await GetAsync<AdoBuildDto>(uri, cancellationToken);
        return AdoMapper.ToRunInfo(dto ?? throw new AdoRequestException("Azure DevOps returned no run.", null));
    }

    public async Task<IReadOnlyList<TimelineRecord>> GetTimelineAsync(RunReference run, CancellationToken cancellationToken)
    {
        var uri = new Uri(run.ProjectUri, $"_apis/build/builds/{run.BuildId}/timeline?{ApiVersion}");
        AdoTimelineDto? dto = await GetAsync<AdoTimelineDto>(uri, cancellationToken);
        return AdoMapper.ToTimelineRecords(dto);
    }

    public async Task<RunInfo?> GetLatestMainRunAsync(PipelineReference pipeline, CancellationToken cancellationToken)
    {
        var uri = new Uri(pipeline.ProjectUri,
            $"_apis/build/builds?definitions={pipeline.DefinitionId}&branchName={Uri.EscapeDataString(MainBranch)}"
            + $"&queryOrder=queueTimeDescending&$top=1&{ApiVersion}");
        AdoBuildListDto? dto = await GetAsync<AdoBuildListDto>(uri, cancellationToken);
        AdoBuildDto? latest = dto?.Value?.FirstOrDefault();
        return latest is null ? null : AdoMapper.ToRunInfo(latest);
    }

    private async Task<T?> GetAsync<T>(Uri uri, CancellationToken cancellationToken) where T : class
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);

        HttpResponseMessage response;
        try
        {
            response = await httpClient.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException exception) when (TlsDiagnostics.IsSecureConnectionFailure(exception))
        {
            tlsDiagnostics.ReportFailure(exception);
            throw new AdoRequestException(TlsFailedMessage, null, exception);
        }
        catch (HttpRequestException exception)
        {
            throw new AdoRequestException(UnreachableMessage, null, exception);
        }

        using (response)
        {
            rateLimitTracker.Record(response);
            logger.LogDebug("GET {Path} returned {StatusCode}", uri.AbsolutePath, (int)response.StatusCode);

            if (response.StatusCode == HttpStatusCode.NoContent)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new AdoRequestException(DescribeFailure(response.StatusCode), response.StatusCode);
            }

            // Azure DevOps can answer a rejected credential with 203 and an HTML sign-in page rather than 401.
            if (response.StatusCode == HttpStatusCode.NonAuthoritativeInformation || response.Content.Headers.ContentType?.MediaType != "application/json")
            {
                throw new AdoRequestException(PatRejectedMessage, HttpStatusCode.Unauthorized);
            }

            try
            {
                return await response.Content.ReadFromJsonAsync<T>(JsonOptions, cancellationToken);
            }
            catch (JsonException exception)
            {
                throw new AdoRequestException("Azure DevOps returned an unexpected response.", response.StatusCode, exception);
            }
        }
    }

    private static string DescribeFailure(HttpStatusCode statusCode) =>
        statusCode switch
        {
            HttpStatusCode.Unauthorized => PatRejectedMessage,
            HttpStatusCode.Forbidden => "The personal access token has no access to this pipeline.",
            HttpStatusCode.NotFound => "The pipeline or run does not exist, or the personal access token has no access to it.",
            HttpStatusCode.TooManyRequests => "Azure DevOps is rate limiting requests; retrying later.",
            _ => $"Azure DevOps returned {(int)statusCode} {statusCode}."
        };
}
