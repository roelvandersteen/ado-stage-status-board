using System.Net;
using System.Security.Claims;
using AdoStageStatusBoard.Web.Ado;
using AdoStageStatusBoard.Web.Authentication;
using Microsoft.Extensions.Options;
using Microsoft.Identity.Client;
using Microsoft.Identity.Web;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace AdoStageStatusBoard.Tests.Web.Authentication;

public sealed class EntraAdoAccessTokenProviderTests
{
    private readonly ITokenAcquisition _tokenAcquisition = Substitute.For<ITokenAcquisition>();
    private readonly AdoCaller _caller = new("tenant/alice", new ClaimsPrincipal(new ClaimsIdentity("test")));
    private readonly EntraAdoAccessTokenProvider _provider;

    public EntraAdoAccessTokenProviderTests()
    {
        _provider = new EntraAdoAccessTokenProvider(_tokenAcquisition, Options.Create(new AzureDevOpsOptions()));
    }

    [Fact]
    public async Task GetAccessTokenAsync_TokenInCache_ReturnsTokenForCallerAndAdoScope()
    {
        // Arrange
        _tokenAcquisition.GetAccessTokenForUserAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<string?>(), Arg.Any<string?>(),
            Arg.Any<ClaimsPrincipal?>(), Arg.Any<TokenAcquisitionOptions?>()).Returns("token");

        // Act
        string token = await _provider.GetAccessTokenAsync(_caller, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("token", token);
        await _tokenAcquisition.Received(1).GetAccessTokenForUserAsync(
            Arg.Is<IEnumerable<string>>(scopes => scopes.SequenceEqual(new[] { AzureDevOpsOptions.DefaultScope })),
            Arg.Any<string?>(), Arg.Any<string?>(), _caller.Principal, Arg.Any<TokenAcquisitionOptions?>());
    }

    [Fact]
    public async Task GetAccessTokenAsync_NoTokenInCache_ThrowsSignInRequired()
    {
        // Arrange
        _tokenAcquisition.GetAccessTokenForUserAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<string?>(), Arg.Any<string?>(),
                Arg.Any<ClaimsPrincipal?>(), Arg.Any<TokenAcquisitionOptions?>())
            .ThrowsAsync(new MicrosoftIdentityWebChallengeUserException(new MsalUiRequiredException("user_null", "No account"), [AzureDevOpsOptions.DefaultScope]));

        // Act
        var exception = await Assert.ThrowsAsync<AdoRequestException>(() => _provider.GetAccessTokenAsync(_caller, TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, exception.StatusCode);
        Assert.Equal(EntraAdoAccessTokenProvider.SignInRequiredMessage, exception.Message);
    }
}
