using AdoStageStatusBoard.Web;

namespace AdoStageStatusBoard.Tests.Web;

public sealed class AppVersionTests
{
    [Theory, InlineData("0.3.0", "0.3.0"), InlineData("0.3.1-alpha.0.2+5f1ce50a", "0.3.1-alpha.0.2"), InlineData(null, "unknown"),
     InlineData("", "unknown")]
    public void WithoutMetadata_InformationalVersion_DropsBuildMetadata(string? informationalVersion, string expected)
    {
        // Act
        var version = AppVersion.WithoutMetadata(informationalVersion);

        // Assert
        Assert.Equal(expected, version);
    }

    [Fact]
    public void Current_BuiltWithMinVer_IsNotUnknown()
    {
        // Act
        var version = AppVersion.Current;

        // Assert
        Assert.NotEqual("unknown", version);
        Assert.DoesNotContain('+', version);
    }
}
