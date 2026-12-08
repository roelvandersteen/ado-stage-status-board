using AdoStageStatusBoard.Core.Models;
using AdoStageStatusBoard.Core.Stages;

namespace AdoStageStatusBoard.Tests.Core;

public sealed class StageMatcherTests
{
    [Theory]
    [InlineData("Prd-CUS", null)]
    [InlineData("Prd_CUS", null)]
    [InlineData("PrdCUS", null)]
    [InlineData("prd - cus", null)]
    [InlineData("Production US", "Prd_CUS")]
    public void Find_StageNamedWithAnySeparator_ReturnsStage(string name, string? identifier)
    {
        // Arrange
        var timeline = new TimelineBuilder();
        timeline.Stage("Build");
        TimelineRecord expected = timeline.Stage(name, identifier);

        // Act
        TimelineRecord? stage = StageMatcher.Find(timeline.Records, DeploymentEnvironment.Prd, Region.CUS);

        // Assert
        Assert.Same(expected, stage);
    }

    [Theory]
    [InlineData("TCH-Prd-CN3", null)]
    [InlineData("tch prd cn3", null)]
    [InlineData("TCH Production China", "TCH_Prd_CN3")]
    [InlineData("A-B-Prd-CN3", null)]
    public void Find_StageNameWithPrefix_ReturnsStage(string name, string? identifier)
    {
        // Arrange
        var timeline = new TimelineBuilder();
        timeline.Stage("Build");
        TimelineRecord expected = timeline.Stage(name, identifier);

        // Act
        TimelineRecord? stage = StageMatcher.Find(timeline.Records, DeploymentEnvironment.Prd, Region.CN3);

        // Assert
        Assert.Same(expected, stage);
    }

    [Fact]
    public void Find_OnlyPrefixedBareEnvironmentStage_MatchesWestEurope()
    {
        // Arrange
        var timeline = new TimelineBuilder();
        TimelineRecord expected = timeline.Stage("VOD-Prd");

        // Act
        TimelineRecord? stage = StageMatcher.Find(timeline.Records, DeploymentEnvironment.Prd, Region.WE);

        // Assert
        Assert.Same(expected, stage);
    }

    [Fact]
    public void Find_PrefixedStageOfOtherRegion_DoesNotMatchBareEnvironment()
    {
        // Arrange
        var timeline = new TimelineBuilder();
        timeline.Stage("TCH-Prd-CN3");

        // Act
        TimelineRecord? stage = StageMatcher.Find(timeline.Records, DeploymentEnvironment.Prd, Region.WE);

        // Assert
        Assert.Null(stage);
    }

    [Theory]
    [InlineData("Prd-CN3", true)]
    [InlineData("TCH-Prd-CN3", true)]
    [InlineData("TCH__Prd_CN3", true)]
    [InlineData("TCHPrd-CN3", false)]
    [InlineData("TCH-Prd-CN3-Smoke", false)]
    [InlineData("TCH-", false)]
    [InlineData(null, false)]
    public void MatchesName_Name_MatchesWholeNameOrNameAfterPrefix(string? name, bool expected)
    {
        // Act
        bool matches = StageMatcher.MatchesName(name, "PRDCN3");

        // Assert
        Assert.Equal(expected, matches);
    }

    [Fact]
    public void Find_OnlyBareEnvironmentStage_MatchesWestEurope()
    {
        // Arrange
        var timeline = new TimelineBuilder();
        TimelineRecord expected = timeline.Stage("Dev");

        // Act
        TimelineRecord? stage = StageMatcher.Find(timeline.Records, DeploymentEnvironment.Dev, Region.WE);

        // Assert
        Assert.Same(expected, stage);
    }

    [Fact]
    public void Find_OnlyBareEnvironmentStage_DoesNotMatchOtherRegion()
    {
        // Arrange
        var timeline = new TimelineBuilder();
        timeline.Stage("Dev");

        // Act
        TimelineRecord? stage = StageMatcher.Find(timeline.Records, DeploymentEnvironment.Dev, Region.CN3);

        // Assert
        Assert.Null(stage);
    }

    [Fact]
    public void Find_BareAndExplicitWestEuropeStages_PrefersExplicit()
    {
        // Arrange
        var timeline = new TimelineBuilder();
        timeline.Stage("Dev");
        TimelineRecord expected = timeline.Stage("Dev-WE");

        // Act
        TimelineRecord? stage = StageMatcher.Find(timeline.Records, DeploymentEnvironment.Dev, Region.WE);

        // Assert
        Assert.Same(expected, stage);
    }

    [Fact]
    public void Find_SimilarPrefix_DoesNotMatch()
    {
        // Arrange
        var timeline = new TimelineBuilder();
        timeline.Stage("Dev-WE-Smoke");
        timeline.Stage("PreDev-WE");

        // Act
        TimelineRecord? stage = StageMatcher.Find(timeline.Records, DeploymentEnvironment.Dev, Region.WE);

        // Assert
        Assert.Null(stage);
    }

    [Fact]
    public void Find_JobWithMatchingName_IsIgnored()
    {
        // Arrange
        var timeline = new TimelineBuilder();
        TimelineRecord build = timeline.Stage("Build");
        timeline.Job(build, "Stg-WE");

        // Act
        TimelineRecord? stage = StageMatcher.Find(timeline.Records, DeploymentEnvironment.Stg, Region.WE);

        // Assert
        Assert.Null(stage);
    }

    [Theory]
    [InlineData("Dev-WE", "DEVWE")]
    [InlineData("cn3_lt", "CN3LT")]
    [InlineData(null, "")]
    public void Normalize_Value_KeepsUpperCaseLettersAndDigits(string? value, string expected)
    {
        // Act & Assert
        Assert.Equal(expected, StageMatcher.Normalize(value));
    }
}
