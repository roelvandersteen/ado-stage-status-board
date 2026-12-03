using System.Net;
using System.Net.Http.Json;
using AdoStageStatusBoard.Web.Security;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AdoStageStatusBoard.Tests.Web;

public sealed class AuthenticationTests(BoardWebApplicationFactory factory) : IClassFixture<BoardWebApplicationFactory>
{
    private sealed record Me(string Name, string AntiforgeryToken);

    [Fact]
    public async Task GetHealthLive_Anonymous_ReturnsOk()
    {
        // Act
        HttpResponseMessage response = await CreateClient().GetAsync("/health/live", TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/index.html")]
    public async Task GetPage_Anonymous_RedirectsToEntra(string path)
    {
        // Act
        HttpResponseMessage response = await CreateClient().GetAsync(path, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith(BoardWebApplicationFactory.AuthorizationEndpoint, response.Headers.Location!.AbsoluteUri);
        Assert.Contains("499b84ac-1321-427f-aa17-267ca6975798%2Fuser_impersonation", response.Headers.Location.Query);
    }

    [Fact]
    public async Task GetApi_Anonymous_ReturnsUnauthorizedWithoutRedirect()
    {
        // Act
        HttpResponseMessage response = await CreateClient().GetAsync("/api/me", TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task GetMe_SignedIn_ReturnsNameAndAntiforgeryToken()
    {
        // Arrange
        HttpClient client = CreateClient();
        client.DefaultRequestHeaders.Add(BoardWebApplicationFactory.TestUserHeader, "Alice");

        // Act
        Me? me = await client.GetFromJsonAsync<Me>("/api/me", TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(me);
        Assert.Equal("Alice", me.Name);
        Assert.False(string.IsNullOrEmpty(me.AntiforgeryToken));
    }

    [Fact]
    public async Task GetPage_SignedIn_ServesBoard()
    {
        // Arrange
        HttpClient client = CreateClient();
        client.DefaultRequestHeaders.Add(BoardWebApplicationFactory.TestUserHeader, "Alice");

        // Act
        HttpResponseMessage response = await client.GetAsync("/", TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task GetSignIn_Anonymous_ChallengesEntra()
    {
        // Act
        HttpResponseMessage response = await CreateClient().GetAsync("/account/signin?returnUrl=%2F%3Fenv%3DPrd", TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith(BoardWebApplicationFactory.AuthorizationEndpoint, response.Headers.Location!.AbsoluteUri);
    }

    [Fact]
    public async Task PostSignOut_WithoutAntiforgeryToken_IsRejected()
    {
        // Arrange
        HttpClient client = CreateClient();
        client.DefaultRequestHeaders.Add(BoardWebApplicationFactory.TestUserHeader, "Alice");

        // Act
        HttpResponseMessage response = await client.PostAsync("/account/signout", null, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PostSignOut_WithAntiforgeryToken_SignsOutAtEntra()
    {
        // Arrange
        HttpClient client = CreateClient();
        client.DefaultRequestHeaders.Add(BoardWebApplicationFactory.TestUserHeader, "Alice");
        Me? me = await client.GetFromJsonAsync<Me>("/api/me", TestContext.Current.CancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/account/signout");
        request.Headers.Add("X-CSRF-TOKEN", me!.AntiforgeryToken);

        // Act
        HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("https://login.example.test/tenant/oauth2/v2.0/logout", response.Headers.Location!.AbsoluteUri);
    }

    [Fact]
    public async Task AnyResponse_SecurityHeadersPresent()
    {
        // Act
        HttpResponseMessage response = await CreateClient().GetAsync("/health/live", TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SecurityHeadersMiddleware.BuildContentSecurityPolicy("https://login.microsoftonline.com/"),
            response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
    }

    private HttpClient CreateClient() =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });
}
