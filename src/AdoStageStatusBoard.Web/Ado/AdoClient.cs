using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AdoStageStatusBoard.Core.Models;

namespace AdoStageStatusBoard.Web.Ado;

/// <summary>
/// Azure DevOps Build REST client. Each call carries the caller's own bearer token and feeds the response's
/// rate-limit headers to <see cref="AdoRateLimitTracker" />. It never retries: the refresh scheduler decides
/// when to call again.
/// </summary>
public sealed class AdoClient(HttpClient httpClient, IAdoAccessTokenProvider tokenProvider, AdoRateLimitTracker rateLimitTracker, ILogger<AdoClient> logger)
    : IAdoClient
{
    internal const string ApiVersion = "api-version=7.1";
    internal const string MainBranch = "refs/heads/main";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<RunInfo> GetRunAsync(AdoCaller caller, RunReference run, CancellationToken cancellationToken)
    {
        var uri = new Uri(run.ProjectUri, $"_apis/build/builds/{run.BuildId}?{ApiVersion}");
        AdoBuildDto? dto = await GetAsync<AdoBuildDto>(caller, uri, cancellationToken);
        return AdoMapper.ToRunInfo(dto ?? throw new AdoRequestException("Azure DevOps returned no run.", null));
    }

    public async Task<IReadOnlyList<TimelineRecord>> GetTimelineAsync(AdoCaller caller, RunReference run, CancellationToken cancellationToken)
    {
        var uri = new Uri(run.ProjectUri, $"_apis/build/builds/{run.BuildId}/timeline?{ApiVersion}");
        AdoTimelineDto? dto = await GetAsync<AdoTimelineDto>(caller, uri, cancellationToken);
        return AdoMapper.ToTimelineRecords(dto);
    }

    public async Task<RunInfo?> GetLatestMainRunAsync(AdoCaller caller, PipelineReference pipeline, CancellationToken cancellationToken)
    {
        var uri = new Uri(pipeline.ProjectUri,
            $"_apis/build/builds?definitions={pipeline.DefinitionId}&branchName={Uri.EscapeDataString(MainBranch)}"
            + $"&queryOrder=queueTimeDescending&$top=1&{ApiVersion}");
        AdoBuildListDto? dto = await GetAsync<AdoBuildListDto>(caller, uri, cancellationToken);
        AdoBuildDto? latest = dto?.Value?.FirstOrDefault();
        return latest is null ? null : AdoMapper.ToRunInfo(latest);
    }

    private async Task<T?> GetAsync<T>(AdoCaller caller, Uri uri, CancellationToken cancellationToken) where T : class
    {
        string token = await tokenProvider.GetAccessTokenAsync(caller, cancellationToken);

        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        HttpResponseMessage response;
        try
        {
            response = await httpClient.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException exception)
        {
            throw new AdoRequestException("Azure DevOps could not be reached.", null, exception);
        }

        using (response)
        {
            rateLimitTracker.Record(caller.Key, response);
            logger.LogDebug("GET {Path} returned {StatusCode}", uri.AbsolutePath, (int)response.StatusCode);

            if (response.StatusCode == HttpStatusCode.NoContent)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new AdoRequestException(DescribeFailure(response.StatusCode), response.StatusCode);
            }

            // Azure DevOps answers an unauthenticated request with 203 and an HTML sign-in page rather than 401.
            if (response.StatusCode == HttpStatusCode.NonAuthoritativeInformation || response.Content.Headers.ContentType?.MediaType != "application/json")
            {
                throw new AdoRequestException("Azure DevOps did not accept the sign-in. Sign in again.", HttpStatusCode.Unauthorized);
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
            HttpStatusCode.Unauthorized => "Azure DevOps did not accept the sign-in. Sign in again.",
            HttpStatusCode.Forbidden => "You have no access to this pipeline in Azure DevOps.",
            HttpStatusCode.NotFound => "The pipeline or run does not exist, or you have no access to it.",
            HttpStatusCode.TooManyRequests => "Azure DevOps is rate limiting requests; retrying later.",
            _ => $"Azure DevOps returned {(int)statusCode} {statusCode}."
        };
}
