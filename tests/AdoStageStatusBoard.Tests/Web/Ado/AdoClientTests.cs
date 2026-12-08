using System.Net;
using System.Security.Authentication;
using System.Text;
using AdoStageStatusBoard.Core.Models;
using AdoStageStatusBoard.Core.Stages;
using AdoStageStatusBoard.Tests.Fixtures;
using AdoStageStatusBoard.Web.Ado;
using AdoStageStatusBoard.Web.Tls;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AdoStageStatusBoard.Tests.Web.Ado;

public sealed class AdoClientTests
{
    public AdoClientTests()
    {
        _tracker = new AdoRateLimitTracker(_time);
        _monitor = new AdoConnectionMonitor(_time, NullLogger<AdoConnectionMonitor>.Instance);
    }

    private static readonly RunReference Run = new(new Uri("https://dev.azure.com/contoso/"), "My Project", 1234);
    private static readonly PipelineReference Pipeline = new(new Uri("https://dev.azure.com/contoso/"), "My Project", 42);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero));
    private readonly AdoRateLimitTracker _tracker;
    private readonly AdoConnectionMonitor _monitor;

    [Theory, InlineData(HttpStatusCode.NotFound), InlineData(HttpStatusCode.Forbidden), InlineData(HttpStatusCode.Unauthorized),
     InlineData(HttpStatusCode.InternalServerError)]
    public async Task GetRunAsync_ErrorStatus_ThrowsWithStatusCode(HttpStatusCode statusCode)
    {
        // Arrange
        AdoClient client = CreateClient(StubHttpMessageHandler.Json("{}", statusCode));

        // Act
        var exception = await Assert.ThrowsAsync<AdoRequestException>(() => client.GetRunAsync(Run, TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(statusCode, exception.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace(exception.Message));
    }

    [Theory, InlineData(HttpStatusCode.NotFound), InlineData(HttpStatusCode.Forbidden), InlineData(HttpStatusCode.InternalServerError)]
    public async Task GetRunAsync_OtherErrorAfterConnectionProblem_ClearsIt(HttpStatusCode statusCode)
    {
        // Arrange
        _monitor.RecordFailure(AdoConnectionProblem.PatRejected, "rejected", null);
        AdoClient client = CreateClient(StubHttpMessageHandler.Json("{}", statusCode));

        // Act
        await Assert.ThrowsAsync<AdoRequestException>(() => client.GetRunAsync(Run, TestContext.Current.CancellationToken));

        // Assert
        Assert.Null(_monitor.GetStatus());
    }

    private AdoClient CreateClient(StubHttpMessageHandler handler)
    {
        return new AdoClient(new HttpClient(handler),
            _tracker,
            new TlsDiagnostics(TimeProvider.System, NullLogger<TlsDiagnostics>.Instance),
            _monitor,
            NullLogger<AdoClient>.Instance);
    }

    [Fact]
    public async Task GetLatestMainRunAsync_NoRuns_ReturnsNull()
    {
        // Arrange
        AdoClient client = CreateClient(StubHttpMessageHandler.Json("""{"count":0,"value":[]}"""));

        // Act
        RunInfo? run = await client.GetLatestMainRunAsync(Pipeline, TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(run);
    }

    [Fact]
    public async Task GetLatestMainRunAsync_RecordedList_QueriesMainAndMapsFirstRun()
    {
        // Arrange
        StubHttpMessageHandler handler = StubHttpMessageHandler.Json(Fixture.Read("build-list.json"));
        AdoClient client = CreateClient(handler);

        // Act
        RunInfo? run = await client.GetLatestMainRunAsync(Pipeline, TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(run);
        Assert.Equal(1240, run.BuildId);
        Assert.Equal(RunStatus.Completed, run.Status);
        Assert.Equal(TimelineRecordResult.SucceededWithIssues, run.Result);
        var query = Assert.Single(handler.Requests).RequestUri!.Query;
        Assert.Contains("definitions=42", query);
        Assert.Contains("branchName=refs%2Fheads%2Fmain", query);
        Assert.Contains("queryOrder=queueTimeDescending", query);
        Assert.Contains("$top=1", query);
    }

    [Fact]
    public async Task GetRunAsync_HtmlSignInPage_ThrowsUnauthorized()
    {
        // Arrange
        AdoClient client = CreateClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NonAuthoritativeInformation)
        {
            Content = new StringContent("<html>Sign in</html>", Encoding.UTF8, "text/html")
        }));

        // Act
        var exception = await Assert.ThrowsAsync<AdoRequestException>(() => client.GetRunAsync(Run, TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, exception.StatusCode);
    }

    [Fact]
    public async Task GetRunAsync_NetworkFailure_LeavesConnectionStateAlone()
    {
        // Arrange
        AdoClient client = CreateClient(new StubHttpMessageHandler(_ => throw new HttpRequestException("connection refused")));

        // Act
        var exception = await Assert.ThrowsAsync<AdoRequestException>(() => client.GetRunAsync(Run, TestContext.Current.CancellationToken));

        // Assert
        Assert.Null(exception.ConnectionProblem);
        Assert.Null(_monitor.GetStatus());
    }

    [Fact]
    public async Task GetRunAsync_NetworkFailure_ThrowsAdoRequestException()
    {
        // Arrange
        AdoClient client = CreateClient(new StubHttpMessageHandler(_ => throw new HttpRequestException("connection refused")));

        // Act & Assert
        var exception = await Assert.ThrowsAsync<AdoRequestException>(() => client.GetRunAsync(Run, TestContext.Current.CancellationToken));
        Assert.Null(exception.StatusCode);
        Assert.Equal(AdoClient.UnreachableMessage, exception.Message);
    }

    [Fact]
    public async Task GetRunAsync_RecordedBuild_MapsRun()
    {
        // Arrange
        StubHttpMessageHandler handler = StubHttpMessageHandler.Json(Fixture.Read("build.json"));
        AdoClient client = CreateClient(handler);

        // Act
        RunInfo run = await client.GetRunAsync(Run, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(1234, run.BuildId);
        Assert.Equal("20261203.4", run.BuildNumber);
        Assert.Equal(42, run.DefinitionId);
        Assert.Equal("payments-api", run.DefinitionName);
        Assert.Equal("refs/heads/main", run.SourceBranch);
        Assert.Equal(RunStatus.InProgress, run.Status);
        Assert.Null(run.Result);
        HttpRequestMessage request = Assert.Single(handler.Requests);
        Assert.Equal("https://dev.azure.com/contoso/My%20Project/_apis/build/builds/1234?api-version=7.1", request.RequestUri!.AbsoluteUri);
    }

    [Fact]
    public async Task GetRunAsync_TooManyRequests_RecordsThrottle()
    {
        // Arrange
        AdoClient client = CreateClient(new StubHttpMessageHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.Add("Retry-After", "30");
            return response;
        }));

        // Act
        await Assert.ThrowsAsync<AdoRequestException>(() => client.GetRunAsync(Run, TestContext.Current.CancellationToken));

        // Assert
        Assert.NotNull(_tracker.GetStatus().PausedUntil);
    }

    [Fact]
    public async Task GetRunAsync_Unauthorized_RecordsConnectionProblem()
    {
        // Arrange
        AdoClient client = CreateClient(new StubHttpMessageHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Unauthorized);
            response.Headers.TryAddWithoutValidation(AdoClient.ServiceErrorHeader, "TF400813%3A%20The%20user%20is%20not%20authorized.");
            return response;
        }));

        // Act
        var exception = await Assert.ThrowsAsync<AdoRequestException>(() => client.GetRunAsync(Run, TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(AdoConnectionProblem.PatRejected, exception.ConnectionProblem);
        Assert.Equal(AdoConnectionProblem.PatRejected, _monitor.GetStatus()?.Problem);
    }

    [Fact]
    public async Task GetRunAsync_UntrustedCertificate_RecordsConnectionProblem()
    {
        // Arrange
        AdoClient client = CreateClient(new StubHttpMessageHandler(_ =>
            throw new HttpRequestException(HttpRequestError.SecureConnectionError, "The SSL connection could not be established")));

        // Act
        var exception = await Assert.ThrowsAsync<AdoRequestException>(() => client.GetRunAsync(Run, TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(AdoConnectionProblem.TlsFailed, exception.ConnectionProblem);
        Assert.Equal(AdoConnectionProblem.TlsFailed, _monitor.GetStatus()?.Problem);
    }

    [Fact]
    public async Task GetRunAsync_UntrustedCertificate_ThrowsTlsFailure()
    {
        // Arrange
        AdoClient client = CreateClient(new StubHttpMessageHandler(_ => throw new HttpRequestException(HttpRequestError.SecureConnectionError,
            "The SSL connection could not be established",
            new AuthenticationException("The remote certificate is invalid"))));

        // Act
        var exception = await Assert.ThrowsAsync<AdoRequestException>(() => client.GetRunAsync(Run, TestContext.Current.CancellationToken));

        // Assert
        Assert.Null(exception.StatusCode);
        Assert.Equal(AdoClient.TlsFailedMessage, exception.Message);
        Assert.IsType<HttpRequestException>(exception.InnerException);
    }

    [Fact]
    public void GetServiceError_EncodedHeader_DecodesAndStripsControlCharacters()
    {
        // Arrange
        using var response = new HttpResponseMessage(HttpStatusCode.Unauthorized);
        response.Headers.TryAddWithoutValidation(AdoClient.ServiceErrorHeader, "TF400813%3A%20Not%20authorized.%0D%0A");

        // Act
        var serviceError = AdoClient.GetServiceError(response);

        // Assert
        Assert.Equal("TF400813: Not authorized.", serviceError);
    }

    [Fact]
    public void GetServiceError_LongText_IsCut()
    {
        // Arrange
        using var response = new HttpResponseMessage(HttpStatusCode.Unauthorized);
        response.Headers.TryAddWithoutValidation(AdoClient.ServiceErrorHeader, new string('x', 1000));

        // Act
        var serviceError = AdoClient.GetServiceError(response);

        // Assert
        Assert.True(serviceError!.Length < 400);
    }

    [Fact]
    public void GetServiceError_NoHeader_ReturnsNull()
    {
        // Arrange
        using var response = new HttpResponseMessage(HttpStatusCode.Unauthorized);

        // Act & Assert
        Assert.Null(AdoClient.GetServiceError(response));
    }

    [Fact]
    public async Task GetTimelineAsync_NoContent_ReturnsEmpty()
    {
        // Arrange
        AdoClient client = CreateClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NoContent)));

        // Act
        var records = await client.GetTimelineAsync(Run, TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(records);
    }

    [Fact]
    public async Task GetTimelineAsync_RecordedTimeline_MapsRecordsUsableForStageEvaluation()
    {
        // Arrange
        AdoClient client = CreateClient(StubHttpMessageHandler.Json(Fixture.Read("timeline.json")));

        // Act
        var records = await client.GetTimelineAsync(Run, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(9, records.Count);
        Assert.Equal(StageState.Succeeded, StageStateMapper.Evaluate([.. records], DeploymentEnvironment.Dev, Region.WE).State);
        Assert.Equal(StageState.Running, StageStateMapper.Evaluate([.. records], DeploymentEnvironment.Stg, Region.WE).State);
        Assert.Equal(StageState.WaitingForApproval, StageStateMapper.Evaluate([.. records], DeploymentEnvironment.Prd, Region.WE).State);
        Assert.Equal(StageState.StageNotFound, StageStateMapper.Evaluate([.. records], DeploymentEnvironment.Prd, Region.CUS).State);
    }
}
