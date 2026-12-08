using System.Text;
using AdoStageStatusBoard.Web.Ado;
using Microsoft.Extensions.Options;

namespace AdoStageStatusBoard.Tests.Web.Ado;

public sealed class PatAuthenticationHandlerTests
{
    [Fact]
    public async Task SendAsync_AnyRequest_AddsPatAsBasicCredentialsWithEmptyUser()
    {
        // Arrange
        StubHttpMessageHandler inner = StubHttpMessageHandler.Json("{}");
        var handler = new PatAuthenticationHandler(Options.Create(new AzureDevOpsOptions { Pat = "secret-pat" })) { InnerHandler = inner };
        // ReSharper disable once ShortLivedHttpClient -- Stub handler never opens a socket.
        using var client = new HttpClient(handler);

        // Act
        await client.GetAsync("https://dev.azure.com/contoso/_apis/projects", TestContext.Current.CancellationToken);

        // Assert
        HttpRequestMessage request = Assert.Single(inner.Requests);
        Assert.Equal("Basic", request.Headers.Authorization!.Scheme);
        Assert.Equal(":secret-pat", Encoding.UTF8.GetString(Convert.FromBase64String(request.Headers.Authorization.Parameter!)));
    }
}
