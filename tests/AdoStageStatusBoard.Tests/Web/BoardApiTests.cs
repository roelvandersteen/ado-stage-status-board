using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AdoStageStatusBoard.Core.Models;
using AdoStageStatusBoard.Tests.Fixtures;
using AdoStageStatusBoard.Tests.Web.Ado;
using AdoStageStatusBoard.Web;
using AdoStageStatusBoard.Web.Ado;
using AdoStageStatusBoard.Web.Refresh;
using AdoStageStatusBoard.Web.Security;
using AdoStageStatusBoard.Web.Tls;
using JetBrains.Annotations;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using static AdoStageStatusBoard.Tests.Web.Refresh.RefreshTestData;

namespace AdoStageStatusBoard.Tests.Web;

/// <summary>
///     End-to-end through the real host. The run cache is shared by all requests (and so by these tests), so every test
///     uses its own build and definition ids.
/// </summary>
public sealed class BoardApiTests : IClassFixture<BoardWebApplicationFactory>
{
    public BoardApiTests(BoardWebApplicationFactory factory)
    {
        _factory = factory;
        factory.AdoClient.GetRunAsync(Arg.Any<RunReference>(), Arg.Any<CancellationToken>())
            .Returns(call => Info(call.Arg<RunReference>().BuildId, RunStatus.InProgress));
        factory.AdoClient.GetLatestMainRunAsync(Arg.Any<PipelineReference>(), Arg.Any<CancellationToken>())
            .Returns(call => Info(call.Arg<PipelineReference>().DefinitionId + 1000, RunStatus.Completed));
        factory.AdoClient.GetTimelineAsync(Arg.Any<RunReference>(), Arg.Any<CancellationToken>()).Returns(RecordedTimeline);
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private static readonly IReadOnlyList<TimelineRecord> RecordedTimeline = LoadRecordedTimeline();

    private readonly BoardWebApplicationFactory _factory;

    private sealed record Board(DateTimeOffset GeneratedAt, string Version, JsonElement? Throttle, Connection? Connection, List<BoardRun> Runs);

    private sealed record Connection(AdoConnectionProblem Problem, string Message);

    private sealed record BoardRun(
        [UsedImplicitly] string Input,
        bool Loaded,
        string? WebUrl,
        string? PipelineName,
        [UsedImplicitly] string? BuildNumber,
        string? Error,
        bool ConnectionError,
        Dictionary<string, Stage>? Stages);

    private sealed record Stage(StageState State, string? Name);

    [Theory, InlineData("localhost"), InlineData("localhost:8080"), InlineData("127.0.0.1:8080")]
    public async Task GetPage_LocalHostHeader_ServesBoard(string host)
    {
        // Arrange
        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.Host = host;

        // Act
        HttpResponseMessage response = await CreateClient().SendAsync(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
    }

    private static string RunUrl(int buildId)
    {
        return $"https://dev.azure.com/contoso/Payments/_build/results?buildId={buildId}";
    }

    private static string PipelineUrl(int definitionId)
    {
        return $"https://dev.azure.com/contoso/Payments/_build?definitionId={definitionId}";
    }

    private HttpClient CreateClient()
    {
        return _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("http://localhost") });
    }

    private async Task<Board> PostBoardAsync(params string[] urls)
    {
        HttpResponseMessage response = await CreateClient().PostAsJsonAsync("/api/board", new { urls }, TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<Board>(Json, TestContext.Current.CancellationToken))!;
    }

    private Task RefreshAsync()
    {
        return _factory.Services.GetRequiredService<RefreshScheduler>().RefreshDueAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>The recorded timeline fixture, mapped the way the real client maps it.</summary>
    private static List<TimelineRecord> LoadRecordedTimeline()
    {
        var client = new AdoClient(new HttpClient(StubHttpMessageHandler.Json(Fixture.Read("timeline.json"))),
            new AdoRateLimitTracker(TimeProvider.System),
            new TlsDiagnostics(TimeProvider.System, NullLogger<TlsDiagnostics>.Instance),
            new AdoConnectionMonitor(TimeProvider.System, NullLogger<AdoConnectionMonitor>.Instance),
            NullLogger<AdoClient>.Instance);
        return [.. client.GetTimelineAsync(Run, CancellationToken.None).GetAwaiter().GetResult()];
    }

    [Fact]
    public async Task AnyResponse_SecurityHeadersPresent()
    {
        // Act
        HttpResponseMessage response = await CreateClient().GetAsync("/health/live", TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(SecurityHeadersMiddleware.ContentSecurityPolicy, response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
    }

    [Fact]
    public async Task GetHealth_AzureDevOpsUsable_LiveAndReady()
    {
        // Act
        HttpResponseMessage live = await CreateClient().GetAsync(BoardPaths.HealthLive, TestContext.Current.CancellationToken);
        HttpResponseMessage ready = await CreateClient().GetAsync(BoardPaths.HealthReady, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
    }

    [Fact]
    public async Task GetHealth_PatRejected_LiveButNotReady()
    {
        // Arrange
        var monitor = _factory.Services.GetRequiredService<AdoConnectionMonitor>();
        monitor.RecordFailure(AdoConnectionProblem.PatRejected, AdoClient.PatRejectedMessage, null);

        try
        {
            // Act
            HttpResponseMessage live = await CreateClient().GetAsync(BoardPaths.HealthLive, TestContext.Current.CancellationToken);
            HttpResponseMessage ready = await CreateClient().GetAsync(BoardPaths.HealthReady, TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal(HttpStatusCode.OK, live.StatusCode);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        }
        finally
        {
            monitor.RecordSuccess();
        }
    }

    [Fact]
    public async Task PostBoard_AfterRefresh_ReturnsEveryEnvironmentAndRegion()
    {
        // Arrange
        string[] urls = [RunUrl(201), PipelineUrl(202)];
        await PostBoardAsync(urls);
        await RefreshAsync();

        // Act
        Board board = await PostBoardAsync(urls);

        // Assert
        Assert.Equal(2, board.Runs.Count);
        BoardRun run = board.Runs[0];
        Assert.True(run.Loaded);
        Assert.Equal("payments-api", run.PipelineName);
        Assert.Equal(15, run.Stages!.Count);
        Assert.Equal(StageState.Succeeded, run.Stages["Dev-WE"].State);
        Assert.Equal(StageState.Running, run.Stages["Stg-WE"].State);
        Assert.Equal(StageState.WaitingForApproval, run.Stages["Prd-WE"].State);
        Assert.Equal("Prd-WE", run.Stages["Prd-WE"].Name);
        Assert.Equal(StageState.StageNotFound, run.Stages["Lt-CN3"].State);
        Assert.Equal("https://dev.azure.com/contoso/Payments/_build/results?buildId=1202", board.Runs[1].WebUrl);
    }

    [Fact]
    public async Task PostBoard_BeforeFirstRefresh_ReturnsUnloadedTiles()
    {
        // Arrange
        var url = RunUrl(101);

        // Act
        Board board = await PostBoardAsync(url);

        // Assert
        BoardRun run = Assert.Single(board.Runs);
        Assert.False(run.Loaded);
        Assert.Equal(url, run.WebUrl);
        Assert.Null(run.Stages);
        Assert.Equal(AppVersion.Current, board.Version);
    }

    [Fact]
    public async Task PostBoard_ForeignHostHeader_IsRejected()
    {
        // Arrange: a DNS-rebinding page reaches the board under its own host name.
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/board");
        request.Content = JsonContent.Create(new { urls = new[] { RunUrl(501) } });
        request.Headers.Host = "attacker.example";

        // Act
        HttpResponseMessage response = await CreateClient().SendAsync(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PostBoard_FormEncodedBody_IsRejected()
    {
        // Arrange: what a cross-site HTML form could send without a CORS preflight.
        using var content = new StringContent($"urls={RunUrl(401)}", Encoding.UTF8, "application/x-www-form-urlencoded");

        // Act
        HttpResponseMessage response = await CreateClient().PostAsync("/api/board", content, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    [Fact]
    public async Task PostBoard_InvalidAndDuplicateUrls_ReportedPerTileInOrder()
    {
        // Act
        Board board = await PostBoardAsync("not a url", RunUrl(301), RunUrl(301) + "&view=logs", " ");

        // Assert
        Assert.Equal(3, board.Runs.Count);
        Assert.NotNull(board.Runs[0].Error);
        Assert.Null(board.Runs[1].Error);
        Assert.Equal("This run is already on the board.", board.Runs[2].Error);
    }

    [Fact]
    public async Task PostBoard_PatRejected_ReportsConnectionOnceAndFlagsTileErrors()
    {
        // Arrange
        var monitor = _factory.Services.GetRequiredService<AdoConnectionMonitor>();
        var url = RunUrl(131);
        _factory.AdoClient.GetRunAsync(Arg.Is<RunReference>(run => run.BuildId == 131), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<RunInfo>(new AdoRequestException(AdoClient.PatRejectedMessage, HttpStatusCode.Unauthorized)
            {
                ConnectionProblem = AdoConnectionProblem.PatRejected
            }));
        await PostBoardAsync(url);
        await RefreshAsync();
        monitor.RecordFailure(AdoConnectionProblem.PatRejected, AdoClient.PatRejectedMessage, null);

        try
        {
            // Act
            Board board = await PostBoardAsync(url);

            // Assert
            Assert.Equal(AdoConnectionProblem.PatRejected, board.Connection?.Problem);
            Assert.Equal(AdoClient.PatRejectedMessage, board.Connection?.Message);
            Assert.True(Assert.Single(board.Runs).ConnectionError);
        }
        finally
        {
            monitor.RecordSuccess();
        }
    }

    [Fact]
    public async Task PostBoard_TooManyUrls_IsRejected()
    {
        // Arrange
        var urls = Enumerable.Range(1000, 101).Select(RunUrl).ToArray();

        // Act
        HttpResponseMessage response = await CreateClient().PostAsJsonAsync("/api/board", new { urls }, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
