using AdoStageStatusBoard.Web.Ado;
using Microsoft.Extensions.Configuration;

namespace AdoStageStatusBoard.Tests.Web.Ado;

public sealed class AdoServiceCollectionExtensionsTests
{
    [Fact]
    public void ValidateConfiguration_PatPresent_DoesNotThrow()
    {
        // Act & Assert
        AdoServiceCollectionExtensions.ValidateConfiguration(Section("pat"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ValidateConfiguration_PatMissing_ThrowsNamingTheSetting(string? pat)
    {
        // Act
        var exception = Assert.Throws<InvalidOperationException>(() => AdoServiceCollectionExtensions.ValidateConfiguration(Section(pat)));

        // Assert
        Assert.Contains("AzureDevOps:Pat", exception.Message);
    }

    private static IConfigurationSection Section(string? pat) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["AzureDevOps:Pat"] = pat })
            .Build()
            .GetSection("AzureDevOps");
}
