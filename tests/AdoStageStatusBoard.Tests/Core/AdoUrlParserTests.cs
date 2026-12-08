using AdoStageStatusBoard.Core.Models;
using AdoStageStatusBoard.Core.Parsing;

namespace AdoStageStatusBoard.Tests.Core;

public sealed class AdoUrlParserTests
{
    [Theory, InlineData("https://dev.azure.com/contoso/Payments/_build/results?buildId=1234", "https://dev.azure.com/contoso/"),
     InlineData("https://dev.azure.com/contoso/Payments/_build/results?buildId=1234&view=logs&s=abc", "https://dev.azure.com/contoso/"),
     InlineData("https://contoso.visualstudio.com/Payments/_build/results?buildId=1234", "https://contoso.visualstudio.com/"),
     InlineData("https://contoso.visualstudio.com/DefaultCollection/Payments/_build/results?buildId=1234",
         "https://contoso.visualstudio.com/DefaultCollection/"),
     InlineData("  https://DEV.AZURE.COM/contoso/Payments/_build/results?BUILDID=1234  ", "https://dev.azure.com/contoso/")]
    public void Parse_RunUrl_ReturnsRunReference(string url, string expectedCollection)
    {
        // Act
        AdoUrlParseResult result = AdoUrlParser.Parse(url);

        // Assert
        Assert.True(result.Success, result.Error);
        var run = Assert.IsType<RunReference>(result.Reference);
        Assert.Equal(new Uri(expectedCollection), run.CollectionUri);
        Assert.Equal("Payments", run.Project);
        Assert.Equal(1234, run.BuildId);
    }

    [Theory, InlineData("https://dev.azure.com/contoso/Payments/_build?definitionId=42"),
     InlineData("https://dev.azure.com/contoso/Payments/_build/latest?definitionId=42&branchName=main"),
     InlineData("https://contoso.visualstudio.com/Payments/_build?definitionId=42&_a=summary")]
    public void Parse_PipelineUrl_ReturnsPipelineReference(string url)
    {
        // Act
        AdoUrlParseResult result = AdoUrlParser.Parse(url);

        // Assert
        Assert.True(result.Success, result.Error);
        var pipeline = Assert.IsType<PipelineReference>(result.Reference);
        Assert.Equal("Payments", pipeline.Project);
        Assert.Equal(42, pipeline.DefinitionId);
    }

    [Theory, InlineData(""), InlineData("not a url"), InlineData("http://dev.azure.com/contoso/Payments/_build/results?buildId=1"),
     InlineData("https://github.com/contoso/Payments/_build/results?buildId=1"), InlineData("https://dev.azure.com/contoso/Payments/_git/repo"),
     InlineData("https://dev.azure.com/contoso/Payments/_build/results"),
     InlineData("https://dev.azure.com/contoso/Payments/_build/results?buildId=abc"),
     InlineData("https://dev.azure.com/contoso/Payments/_build/results?buildId=0"), InlineData("https://dev.azure.com/"),
     InlineData("https://.visualstudio.com/Payments/_build/results?buildId=1")]
    public void Parse_InvalidUrl_ReturnsError(string url)
    {
        // Act
        AdoUrlParseResult result = AdoUrlParser.Parse(url);

        // Assert
        Assert.False(result.Success);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
    }

    [Fact]
    public void Key_RunAndPipelineWithSameId_Differ()
    {
        // Arrange
        AdoReference run = AdoUrlParser.Parse("https://dev.azure.com/contoso/Payments/_build/results?buildId=9").Reference!;
        AdoReference pipeline = AdoUrlParser.Parse("https://dev.azure.com/contoso/Payments/_build?definitionId=9").Reference!;

        // Act & Assert
        Assert.NotEqual(run.Key, pipeline.Key);
    }

    [Fact]
    public void Key_SameRunDifferentSpelling_IsEqual()
    {
        // Arrange
        AdoReference first = AdoUrlParser.Parse("https://dev.azure.com/Contoso/Payments/_build/results?buildId=9").Reference!;
        AdoReference second = AdoUrlParser.Parse("https://dev.azure.com/contoso/payments/_build/results?buildId=9&view=logs").Reference!;

        // Act & Assert
        Assert.Equal(first.Key, second.Key);
    }

    [Fact]
    public void Parse_ProjectWithSpace_UnescapesProjectAndEscapesProjectUri()
    {
        // Act
        AdoUrlParseResult result = AdoUrlParser.Parse("https://dev.azure.com/contoso/My%20Project/_build/results?buildId=5");

        // Assert
        Assert.True(result.Success, result.Error);
        Assert.Equal("My Project", result.Reference.Project);
        Assert.Equal("https://dev.azure.com/contoso/My%20Project/", result.Reference.ProjectUri.AbsoluteUri);
    }

    [Fact]
    public void Parse_UrlWithBuildIdAndDefinitionId_PrefersRun()
    {
        // Act
        AdoUrlParseResult result = AdoUrlParser.Parse("https://dev.azure.com/contoso/Payments/_build/results?buildId=7&definitionId=42");

        // Assert
        Assert.IsType<RunReference>(result.Reference);
    }

    [Fact]
    public void WebUri_Run_PointsToResultsPage()
    {
        // Arrange
        var run = (RunReference)AdoUrlParser.Parse("https://contoso.visualstudio.com/Payments/_build/results?buildId=9&view=logs").Reference!;

        // Act & Assert
        Assert.Equal("https://contoso.visualstudio.com/Payments/_build/results?buildId=9", run.WebUri.AbsoluteUri);
    }
}
