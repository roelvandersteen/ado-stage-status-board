using AdoStageStatusBoard.Web.Security;

namespace AdoStageStatusBoard.Tests.Web.Security;

public sealed class SecurityHeadersMiddlewareTests
{
    [Theory]
    [InlineData("default-src 'self';")]
    [InlineData("script-src 'self';")]
    [InlineData("connect-src 'self';")]
    [InlineData("form-action 'self';")]
    [InlineData("frame-ancestors 'none'")]
    public void ContentSecurityPolicy_OnlyAllowsOwnOrigin(string directive)
    {
        // Act & Assert
        Assert.Contains(directive, SecurityHeadersMiddleware.ContentSecurityPolicy);
        Assert.DoesNotContain("unsafe-inline", SecurityHeadersMiddleware.ContentSecurityPolicy);
    }
}
