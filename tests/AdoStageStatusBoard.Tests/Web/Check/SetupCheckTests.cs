using System.Net;
using AdoStageStatusBoard.Core.Models;
using AdoStageStatusBoard.Web.Ado;
using AdoStageStatusBoard.Web.Check;
using AdoStageStatusBoard.Web.Tls;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using static AdoStageStatusBoard.Tests.Web.Refresh.RefreshTestData;

namespace AdoStageStatusBoard.Tests.Web.Check;

public sealed class SetupCheckTests
{
    private const string PatKey = "AzureDevOps:Pat";

    private readonly IAdoClient _client = Substitute.For<IAdoClient>();

    [Theory, InlineData(true, true), InlineData(false, false)]
    public async Task CheckPatAsync_NoPat_FailsOnlyWhenUrlGiven(bool withUrl, bool expectFailure)
    {
        // Act
        CheckLine line = Assert.Single(await CreateCheck(null).CheckPatAsync(withUrl ? Run : null, TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(expectFailure ? CheckOutcome.Failed : CheckOutcome.Skipped, line.Outcome);
    }

    private SetupCheck CreateCheck(string? pat)
    {
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [PatKey] = pat }).Build();
        return new SetupCheck(new TrustStoreInspector(TimeProvider.System, NullLogger<TrustStoreInspector>.Instance), _client, configuration);
    }

    [Fact]
    public async Task CheckPatAsync_NoUrl_Skips()
    {
        // Act
        CheckLine line = Assert.Single(await CreateCheck("pat").CheckPatAsync(null, TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(CheckOutcome.Skipped, line.Outcome);
    }

    [Fact]
    public async Task CheckPatAsync_PipelineWithoutMainRun_Succeeds()
    {
        // Arrange
        _client.GetLatestMainRunAsync(Pipeline, Arg.Any<CancellationToken>()).Returns((RunInfo?)null);

        // Act
        CheckLine line = Assert.Single(await CreateCheck("pat").CheckPatAsync(Pipeline, TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(CheckOutcome.Ok, line.Outcome);
        Assert.Contains("no run on main yet", line.Text);
    }

    [Fact]
    public async Task CheckPatAsync_ReadableRun_Succeeds()
    {
        // Arrange
        _client.GetRunAsync(Run, Arg.Any<CancellationToken>()).Returns(Info(1234, RunStatus.Completed));

        // Act
        CheckLine line = Assert.Single(await CreateCheck("pat").CheckPatAsync(Run, TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(CheckOutcome.Ok, line.Outcome);
        Assert.Contains("payments-api run 2026.1234", line.Text);
    }

    [Fact]
    public async Task CheckPatAsync_Rejected_FailsWithMessage()
    {
        // Arrange
        _client.GetRunAsync(Run, Arg.Any<CancellationToken>())
            .ThrowsAsync(new AdoRequestException(AdoClient.PatRejectedMessage, HttpStatusCode.Unauthorized));

        // Act
        CheckLine line = Assert.Single(await CreateCheck("pat").CheckPatAsync(Run, TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(CheckOutcome.Failed, line.Outcome);
        Assert.Contains(AdoClient.PatRejectedMessage, line.Text);
    }

    [Fact]
    public async Task CheckPatAsync_TrailingLineBreak_FailsWithoutCallingAzureDevOps()
    {
        // Act
        CheckLine line = Assert.Single(await CreateCheck("pat\r\n").CheckPatAsync(Run, TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(CheckOutcome.Failed, line.Outcome);
        Assert.Contains("line break", line.Text);
        await _client.DidNotReceive().GetRunAsync(Arg.Any<RunReference>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CheckTlsAsync_NothingListening_Fails()
    {
        // Act
        CheckLine line = await SetupCheck.CheckTlsAsync(new Uri("https://127.0.0.1:1/"), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(CheckOutcome.Failed, line.Outcome);
        Assert.Contains("could not connect", line.Text);
    }

    [Fact]
    public void DescribeTrustStore_OnlySystemDirectory_Skips()
    {
        // Act
        CheckLine line = Assert.Single(SetupCheck.DescribeTrustStore([]));

        // Assert
        Assert.Equal(CheckOutcome.Skipped, line.Outcome);
    }

    [Fact]
    public void DescribeTrustStore_ValidAndBrokenFiles_ReportsEach()
    {
        // Arrange
        var now = new DateTimeOffset(2026, 12, 8, 10, 0, 0, TimeSpan.Zero);
        CertificateFileReport[] reports =
        [
            new("/certs/root.pem", [new CertificateReport("CN=Proxy Root", "AB12", now.AddYears(1), [])], null),
            new("/certs/empty.pem", [], "is empty"),
            new("/certs/leaf.pem", [new CertificateReport("CN=Leaf", "CD34", now.AddYears(1), ["is not a CA certificate"])], null)
        ];

        // Act
        var lines = SetupCheck.DescribeTrustStore(reports);

        // Assert
        Assert.Equal([CheckOutcome.Ok, CheckOutcome.Failed, CheckOutcome.Failed], lines.Select(line => line.Outcome));
        Assert.Contains("CN=Proxy Root", lines[0].Text);
        Assert.Contains("/certs/empty.pem is empty", lines[1].Text);
        Assert.Contains("is not a CA certificate", lines[2].Details);
    }

    [Fact]
    public void ParseArguments_CheckFollowedByOption_HasNoUrl()
    {
        // Act
        var (enabled, url, hostArguments) = SetupCheck.ParseArguments(["--check", "--x", "y"]);

        // Assert
        Assert.True(enabled);
        Assert.Null(url);
        Assert.Equal(["--x", "y"], hostArguments);
    }

    [Fact]
    public void ParseArguments_CheckWithUrl_SplitsBothOff()
    {
        // Act
        var (enabled, url, hostArguments) =
            SetupCheck.ParseArguments(["--check", "https://dev.azure.com/contoso/P/_build?definitionId=1", "--x", "y"]);

        // Assert
        Assert.True(enabled);
        Assert.Equal("https://dev.azure.com/contoso/P/_build?definitionId=1", url);
        Assert.Equal(["--x", "y"], hostArguments);
    }

    [Fact]
    public void ParseArguments_NoCheck_PassesEverythingToHost()
    {
        // Act
        var (enabled, url, hostArguments) = SetupCheck.ParseArguments(["--urls", "http://+:8080"]);

        // Assert
        Assert.False(enabled);
        Assert.Null(url);
        Assert.Equal(["--urls", "http://+:8080"], hostArguments);
    }

    [Fact]
    public async Task RunAsync_UnusableUrl_ReturnsUsageExitCode()
    {
        // Arrange
        await using var output = new StringWriter();

        // Act
        var exitCode = await CreateCheck("pat").RunAsync("https://example.com/not-a-pipeline", output, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SetupCheck.UsageExitCode, exitCode);
        Assert.StartsWith("Cannot check", output.ToString());
    }
}
