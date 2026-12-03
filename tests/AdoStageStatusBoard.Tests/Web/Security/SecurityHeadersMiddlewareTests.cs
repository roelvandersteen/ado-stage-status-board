using AdoStageStatusBoard.Web.Security;

namespace AdoStageStatusBoard.Tests.Web.Security;

public sealed class SecurityHeadersMiddlewareTests
{
    [Theory]
    [InlineData(null, "form-action 'self' https://login.microsoftonline.com;")]
    [InlineData("https://login.microsoftonline.us/", "form-action 'self' https://login.microsoftonline.us;")]
    public void BuildContentSecurityPolicy_IdentityInstance_AllowsOnlyThatFormTarget(string? instance, string expected)
    {
        // Act
        string policy = SecurityHeadersMiddleware.BuildContentSecurityPolicy(instance);

        // Assert
        Assert.Contains(expected, policy);
        Assert.Contains("script-src 'self';", policy);
        Assert.DoesNotContain("unsafe-inline", policy);
    }
}
