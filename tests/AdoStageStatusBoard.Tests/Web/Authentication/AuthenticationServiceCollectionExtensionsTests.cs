using AdoStageStatusBoard.Web.Authentication;
using Microsoft.Extensions.Configuration;

namespace AdoStageStatusBoard.Tests.Web.Authentication;

public sealed class AuthenticationServiceCollectionExtensionsTests
{
    [Fact]
    public void ValidateEntraConfiguration_Complete_DoesNotThrow()
    {
        // Arrange
        IConfigurationSection azureAd = AzureAd(("TenantId", "t"), ("ClientId", "c"), ("ClientSecret", "s"));

        // Act & Assert
        AuthenticationServiceCollectionExtensions.ValidateEntraConfiguration(azureAd);
    }

    [Fact]
    public void ValidateEntraConfiguration_CertificateInsteadOfSecret_DoesNotThrow()
    {
        // Arrange
        IConfigurationSection azureAd = AzureAd(("TenantId", "t"), ("ClientId", "c"), ("ClientCredentials:0:SourceType", "Path"));

        // Act & Assert
        AuthenticationServiceCollectionExtensions.ValidateEntraConfiguration(azureAd);
    }

    [Fact]
    public void ValidateEntraConfiguration_Empty_NamesEveryMissingSetting()
    {
        // Arrange
        IConfigurationSection azureAd = AzureAd(("TenantId", ""));

        // Act
        var exception = Assert.Throws<InvalidOperationException>(() => AuthenticationServiceCollectionExtensions.ValidateEntraConfiguration(azureAd));

        // Assert
        Assert.Contains("AzureAd:TenantId", exception.Message);
        Assert.Contains("AzureAd:ClientId", exception.Message);
        Assert.Contains("AzureAd:ClientSecret", exception.Message);
    }

    private static IConfigurationSection AzureAd(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(value => new KeyValuePair<string, string?>($"AzureAd:{value.Key}", value.Value)))
            .Build()
            .GetSection("AzureAd");
}
