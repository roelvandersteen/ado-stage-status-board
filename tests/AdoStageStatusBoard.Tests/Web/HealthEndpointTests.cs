using System.Net;
using AdoStageStatusBoard.Web;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AdoStageStatusBoard.Tests.Web;

public sealed class HealthEndpointTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task GetLive_HostStarted_ReturnsOk()
    {
        // Arrange
        HttpClient client = factory.CreateClient();

        // Act
        HttpResponseMessage response = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
