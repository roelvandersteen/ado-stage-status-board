using AdoStageStatusBoard.Web.Ado;
using Microsoft.Extensions.Configuration;

namespace AdoStageStatusBoard.Tests.Web.Ado;

public sealed class AdoServiceCollectionExtensionsTests
{
    [Theory, InlineData(null), InlineData(""), InlineData("   ")]
    public void ValidateConfiguration_PatMissing_ThrowsNamingTheSetting(string? pat)
    {
        // Act
        var exception = Assert.Throws<InvalidOperationException>(() => AdoServiceCollectionExtensions.ValidateConfiguration(Section(pat)));

        // Assert
        Assert.Contains("AzureDevOps:Pat", exception.Message);
    }

    [Theory, InlineData(null), InlineData(""), InlineData("abcdefghijklmnopqrstuvwxyz0123456789")]
    public void DescribePatProblem_PlausibleToken_ReturnsNull(string? pat)
    {
        // Act & Assert
        Assert.Null(AdoServiceCollectionExtensions.DescribePatProblem(pat));
    }

    [Theory, InlineData("abc123\n", "starts or ends with whitespace"), InlineData("abc123\r", "starts or ends with whitespace"),
     InlineData(" abc123", "starts or ends with whitespace"), InlineData("abc 123", "contains whitespace"),
     InlineData("abc\a123", "contains whitespace or control characters")]
    public void DescribePatProblem_MalformedToken_DescribesProblemWithoutToken(string pat, string expected)
    {
        // Act
        var problem = AdoServiceCollectionExtensions.DescribePatProblem(pat);

        // Assert
        Assert.NotNull(problem);
        Assert.StartsWith(expected, problem);
        Assert.DoesNotContain("abc", problem);
    }

    private static IConfigurationSection Section(string? pat)
    {
        return new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["AzureDevOps:Pat"] = pat })
            .Build()
            .GetSection("AzureDevOps");
    }

    [Fact]
    public void ValidateConfiguration_PatPresent_DoesNotThrow()
    {
        // Act & Assert
        AdoServiceCollectionExtensions.ValidateConfiguration(Section("pat"));
    }
}
