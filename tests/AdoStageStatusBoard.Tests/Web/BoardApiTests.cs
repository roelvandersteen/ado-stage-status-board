using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using AdoStageStatusBoard.Core.Models;
using AdoStageStatusBoard.Tests.Fixtures;
using AdoStageStatusBoard.Web.Ado;
using AdoStageStatusBoard.Web.Refresh;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using static AdoStageStatusBoard.Tests.Web.Refresh.RefreshTestData;

namespace AdoStageStatusBoard.Tests.Web;

public sealed class BoardApiTests : IClassFixture<BoardWebApplicationFactory>
{
    private const string RunUrl = "https://dev.azure.com/contoso/Payments/_build/results?buildId=1234";
    private const string PipelineUrl = "https://dev.azure.com/contoso/Payments/_build?definitionId=42";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private readonly BoardWebApplicationFactory _factory;

    public BoardApiTests(BoardWebApplicationFactory factory)
    {
        _factory = factory;
        factory.AdoClient.ClearReceivedCalls();
        factory.AdoClient.GetRunAsync(Arg.Any<AdoCaller>(), Arg.Any<RunReference>(), Arg.Any<CancellationToken>()).Returns(Info(1234, RunStatus.InProgress));
        factory.AdoClient.GetLatestMainRunAsync(Arg.Any<AdoCaller>(), Arg.Any<PipelineReference>(), Arg.Any<CancellationToken>())
            .Returns(Info(1240, RunStatus.Completed));
        factory.AdoClient.GetTimelineAsync(Arg.Any<AdoCaller>(), Arg.Any<RunReference>(), Arg.Any<CancellationToken>())
            .Returns(_ => new AdoClientTimeline().Records);
    }

    private sealed record Board(DateTimeOffset GeneratedAt, JsonElement? Throttle, List<BoardRun> Runs);

    private sealed record BoardRun(string Input, bool Loaded, string? WebUrl, string? PipelineName, string? BuildNumber, string? Error,
        Dictionary<string, Stage>? Stages);

    private sealed record Stage(StageState State, string? Name);

    private sealed record Me(string Name, string AntiforgeryToken);

    [Fact]
    public async Task PostBoard_BeforeFirstRefresh_ReturnsUnloadedTiles()
    {
        // Arrange
        HttpClient client = await SignedInClientAsync("Carol");

        // Act
        Board board = await PostBoardAsync(client, RunUrl);

        // Assert
        BoardRun run = Assert.Single(board.Runs);
        Assert.False(run.Loaded);
        Assert.Equal(RunUrl, run.WebUrl);
        Assert.Null(run.Stages);
    }

    [Fact]
    public async Task PostBoard_AfterRefresh_ReturnsEveryEnvironmentAndRegion()
    {
        // Arrange
        HttpClient client = await SignedInClientAsync("Dave");
        await PostBoardAsync(client, RunUrl, PipelineUrl);
        await RefreshAsync();

        // Act
        Board board = await PostBoardAsync(client, RunUrl, PipelineUrl);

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
        Assert.Equal("https://dev.azure.com/contoso/Payments/_build/results?buildId=1240", board.Runs[1].WebUrl);
    }

    [Fact]
    public async Task PostBoard_InvalidAndDuplicateUrls_ReportedPerTileInOrder()
    {
        // Arrange
        HttpClient client = await SignedInClientAsync("Erin");

        // Act
        Board board = await PostBoardAsync(client, "not a url", RunUrl, RunUrl + "&view=logs", " ");

        // Assert
        Assert.Equal(3, board.Runs.Count);
        Assert.NotNull(board.Runs[0].Error);
        Assert.Null(board.Runs[1].Error);
        Assert.Equal("This run is already on the board.", board.Runs[2].Error);
    }

    [Fact]
    public async Task PostBoard_WithoutAntiforgeryToken_IsRejected()
    {
        // Arrange
        HttpClient client = CreateClient("Frank");

        // Act
        HttpResponseMessage response = await client.PostAsJsonAsync("/api/board", new { urls = new[] { RunUrl } }, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PostBoard_TooManyUrls_IsRejected()
    {
        // Arrange
        HttpClient client = await SignedInClientAsync("Grace");
        string[] urls = Enumerable.Range(1, 101).Select(id => $"https://dev.azure.com/contoso/Payments/_build/results?buildId={id}").ToArray();

        // Act
        HttpResponseMessage response = await client.PostAsJsonAsync("/api/board", new { urls }, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PostBoard_Anonymous_ReturnsUnauthorized()
    {
        // Arrange
        HttpClient client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });

        // Act
        HttpResponseMessage response = await client.PostAsJsonAsync("/api/board", new { urls = new[] { RunUrl } }, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private HttpClient CreateClient(string user)
    {
        HttpClient client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Add(BoardWebApplicationFactory.TestUserHeader, user);
        return client;
    }

    private async Task<HttpClient> SignedInClientAsync(string user)
    {
        HttpClient client = CreateClient(user);
        Me? me = await client.GetFromJsonAsync<Me>("/api/me", TestContext.Current.CancellationToken);
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", me!.AntiforgeryToken);
        return client;
    }

    private static async Task<Board> PostBoardAsync(HttpClient client, params string[] urls)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync("/api/board", new { urls }, TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<Board>(Json, TestContext.Current.CancellationToken))!;
    }

    private Task RefreshAsync() => _factory.Services.GetRequiredService<RefreshScheduler>().RefreshDueAsync(TestContext.Current.CancellationToken);

    /// <summary>The recorded timeline fixture, mapped the way the real client maps it.</summary>
    private sealed class AdoClientTimeline
    {
        public IReadOnlyList<TimelineRecord> Records { get; } = LoadRecords();

        private static List<TimelineRecord> LoadRecords()
        {
            var handler = Ado.StubHttpMessageHandler.Json(Fixture.Read("timeline.json"));
            var tokens = Substitute.For<IAdoAccessTokenProvider>();
            var client = new AdoClient(new HttpClient(handler), tokens, new AdoRateLimitTracker(TimeProvider.System),
                Microsoft.Extensions.Logging.Abstractions.NullLogger<AdoClient>.Instance);
            return [.. client.GetTimelineAsync(Alice, Run, CancellationToken.None).GetAwaiter().GetResult()];
        }
    }
}
