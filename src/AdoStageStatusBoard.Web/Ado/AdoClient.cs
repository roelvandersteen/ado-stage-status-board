using System.Net;
using System.Text.Json;
using AdoStageStatusBoard.Core.Models;
using AdoStageStatusBoard.Web.Tls;

namespace AdoStageStatusBoard.Web.Ado;

/// <summary>
///     Azure DevOps Build REST client. Authentication is added by <see cref="PatAuthenticationHandler" />. Every response
///     feeds its rate-limit headers to <see cref="AdoRateLimitTracker" />. It never retries: the refresh scheduler decides
///     when to call again.
/// </summary>
public sealed class AdoClient(
    HttpClient httpClient,
    AdoRateLimitTracker rateLimitTracker,
    TlsDiagnostics tlsDiagnostics,
    AdoConnectionMonitor connectionMonitor,
    ILogger<AdoClient> logger) : IAdoClient
{
    internal const string ApiVersion = "api-version=7.1";
    internal const string MainBranch = "refs/heads/main";
    internal const string PatRejectedMessage = "Azure DevOps rejected the personal access token: it may have expired or lack the Build (Read) scope.";
    internal const string UnreachableMessage = "Azure DevOps could not be reached.";

    internal const string TlsFailedMessage =
        "The secure connection to Azure DevOps failed, most likely because its certificate is not trusted. Behind a TLS-inspecting proxy? See docs/running.md.";

    internal const string ServiceErrorHeader = "X-TFS-ServiceError";
    internal const string JsonMediaType = "application/json";
    private const int MaxServiceErrorLength = 300;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<RunInfo?> GetLatestMainRunAsync(PipelineReference pipeline, CancellationToken cancellationToken)
    {
        var uri = new Uri(pipeline.ProjectUri,
            $"_apis/build/builds?definitions={pipeline.DefinitionId}&branchName={Uri.EscapeDataString(MainBranch)}" +
            $"&queryOrder=queueTimeDescending&$top=1&{ApiVersion}");
        var dto = await GetAsync<AdoBuildListDto>(uri, cancellationToken);
        AdoBuildDto? latest = dto?.Value?.FirstOrDefault();
        return latest is null ? null : AdoMapper.ToRunInfo(latest);
    }

    public async Task<RunInfo> GetRunAsync(RunReference run, CancellationToken cancellationToken)
    {
        var uri = new Uri(run.ProjectUri, $"_apis/build/builds/{run.BuildId}?{ApiVersion}");
        var dto = await GetAsync<AdoBuildDto>(uri, cancellationToken);
        return AdoMapper.ToRunInfo(dto ?? throw new AdoRequestException("Azure DevOps returned no run.", null));
    }

    public async Task<IReadOnlyList<TimelineRecord>> GetTimelineAsync(RunReference run, CancellationToken cancellationToken)
    {
        var uri = new Uri(run.ProjectUri, $"_apis/build/builds/{run.BuildId}/timeline?{ApiVersion}");
        var dto = await GetAsync<AdoTimelineDto>(uri, cancellationToken);
        return AdoMapper.ToTimelineRecords(dto);
    }

    /// <summary>Azure DevOps' own error text (URL-encoded in a header), cleaned up for a log line.</summary>
    internal static string? GetServiceError(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues(ServiceErrorHeader, out var values) || values.FirstOrDefault() is not { } raw)
        {
            return null;
        }

        var text = new string([.. Uri.UnescapeDataString(raw).Where(character => !char.IsControl(character))]).Trim();
        if (text.Length == 0)
        {
            return null;
        }

        return text.Length > MaxServiceErrorLength ? text[..MaxServiceErrorLength] + "…" : text;
    }

    /// <summary>
    ///     A 401, or a success answered with something other than JSON: Azure DevOps can answer a rejected credential with
    ///     203 and an HTML sign-in page.
    /// </summary>
    internal static bool IsPatRejected(HttpResponseMessage response)
    {
        return response.StatusCode == HttpStatusCode.Unauthorized || (response.IsSuccessStatusCode &&
                                                                      response.StatusCode != HttpStatusCode.NoContent &&
                                                                      (response.StatusCode == HttpStatusCode.NonAuthoritativeInformation ||
                                                                       response.Content.Headers.ContentType?.MediaType != JsonMediaType));
    }

    private static string DescribeFailure(HttpStatusCode statusCode)
    {
        return statusCode switch
        {
            HttpStatusCode.Forbidden => "The personal access token has no access to this pipeline.",
            HttpStatusCode.NotFound => "The pipeline or run does not exist, or the personal access token has no access to it.",
            HttpStatusCode.TooManyRequests => "Azure DevOps is rate limiting requests; retrying later.",
            _ => $"Azure DevOps returned {(int)statusCode} {statusCode}."
        };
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
            connectionMonitor.RecordFailure(AdoConnectionProblem.TlsFailed, TlsFailedMessage, null);
            throw new AdoRequestException(TlsFailedMessage, null, exception) { ConnectionProblem = AdoConnectionProblem.TlsFailed };
        }
        catch (HttpRequestException exception)
        {
            throw new AdoRequestException(UnreachableMessage, null, exception);
        }

        using (response)
        {
            rateLimitTracker.Record(response);
            logger.LogDebug("GET {Path} returned {StatusCode}", uri.AbsolutePath, (int)response.StatusCode);

            if (IsPatRejected(response))
            {
                connectionMonitor.RecordFailure(AdoConnectionProblem.PatRejected, PatRejectedMessage, GetServiceError(response));
                throw new AdoRequestException(PatRejectedMessage, HttpStatusCode.Unauthorized)
                {
                    ConnectionProblem = AdoConnectionProblem.PatRejected
                };
            }

            // Any other answer proves that TLS and the token work, even when this run fails.
            connectionMonitor.RecordSuccess();

            if (response.StatusCode == HttpStatusCode.NoContent)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new AdoRequestException(DescribeFailure(response.StatusCode), response.StatusCode);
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
}
