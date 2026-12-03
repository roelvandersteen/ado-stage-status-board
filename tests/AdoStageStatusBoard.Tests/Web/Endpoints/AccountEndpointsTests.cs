using AdoStageStatusBoard.Web.Endpoints;

namespace AdoStageStatusBoard.Tests.Web.Endpoints;

public sealed class AccountEndpointsTests
{
    [Theory]
    [InlineData("/", true)]
    [InlineData("/?env=Prd&region=CUS", true)]
    [InlineData("/board", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("https://evil.example/", false)]
    [InlineData("//evil.example/", false)]
    [InlineData("/\\evil.example/", false)]
    [InlineData("board", false)]
    public void IsLocal_ReturnUrl_OnlyAcceptsSameSitePaths(string? url, bool expected)
    {
        // Act & Assert
        Assert.Equal(expected, AccountEndpoints.IsLocal(url));
    }
}
