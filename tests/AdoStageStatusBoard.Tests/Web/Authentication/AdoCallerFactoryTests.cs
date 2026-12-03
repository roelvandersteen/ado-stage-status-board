using System.Security.Claims;
using AdoStageStatusBoard.Web.Ado;
using AdoStageStatusBoard.Web.Authentication;

namespace AdoStageStatusBoard.Tests.Web.Authentication;

public sealed class AdoCallerFactoryTests
{
    [Fact]
    public void FromPrincipal_ObjectAndTenantId_KeysByBoth()
    {
        // Arrange
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("oid", "user-1"), new Claim("tid", "tenant-1")], "test"));

        // Act
        AdoCaller caller = AdoCallerFactory.FromPrincipal(principal);

        // Assert
        Assert.Equal("tenant-1/user-1", caller.Key);
        Assert.Same(principal, caller.Principal);
    }

    [Fact]
    public void FromPrincipal_MissingObjectId_Throws()
    {
        // Arrange
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("tid", "tenant-1")], "test"));

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => AdoCallerFactory.FromPrincipal(principal));
    }
}
