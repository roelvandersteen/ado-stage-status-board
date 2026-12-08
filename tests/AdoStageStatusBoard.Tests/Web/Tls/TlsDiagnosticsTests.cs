using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using AdoStageStatusBoard.Web.Tls;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AdoStageStatusBoard.Tests.Web.Tls;

public sealed class TlsDiagnosticsTests
{
    public TlsDiagnosticsTests()
    {
        _diagnostics = new TlsDiagnostics(_timeProvider, NullLogger<TlsDiagnostics>.Instance);
    }

    private static readonly DateTimeOffset Now = new(2026, 12, 8, 10, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _timeProvider = new(Now);
    private readonly TlsDiagnostics _diagnostics;

    [Theory, InlineData(SslPolicyErrors.None, true), InlineData(SslPolicyErrors.RemoteCertificateChainErrors, false),
     InlineData(SslPolicyErrors.RemoteCertificateNameMismatch, false), InlineData(SslPolicyErrors.RemoteCertificateNotAvailable, false)]
    public void ValidateServerCertificate_PolicyErrors_KeepsTheDefaultDecision(SslPolicyErrors errors, bool expected)
    {
        // Act
        var accepted = _diagnostics.ValidateServerCertificate(new object(), null, null, errors);

        // Assert
        Assert.Equal(expected, accepted);
    }

    [Theory, InlineData(HttpRequestError.SecureConnectionError, false, true), InlineData(HttpRequestError.Unknown, true, true),
     InlineData(HttpRequestError.NameResolutionError, false, false), InlineData(HttpRequestError.ConnectionError, false, false)]
    public void IsSecureConnectionFailure_Exception_ClassifiesByErrorAndInnerException(HttpRequestError error, bool authenticationInner,
        bool expected)
    {
        // Arrange
        Exception? inner = authenticationInner ? new AuthenticationException("The remote certificate is invalid") : null;
        var exception = new HttpRequestException(error, "failed", inner);

        // Act
        var isSecureConnectionFailure = TlsDiagnostics.IsSecureConnectionFailure(exception);

        // Assert
        Assert.Equal(expected, isSecureConnectionFailure);
    }

    [Fact]
    public void DescribeChain_NoCertificate_SaysSo()
    {
        // Act
        var description = TlsDiagnostics.DescribeChain(null, null);

        // Assert
        Assert.Contains("no certificate", description);
    }

    [Fact]
    public void DescribeChain_NoChain_DescribesServerCertificate()
    {
        // Arrange
        using X509Certificate2 leaf = TestCertificates.CreateSelfSignedLeaf("CN=dev.azure.com", Now.AddYears(-1), Now.AddYears(1));

        // Act
        var description = TlsDiagnostics.DescribeChain(leaf, null);

        // Assert
        Assert.Contains("CN=dev.azure.com, issued by CN=dev.azure.com", description);
    }

    [Fact]
    public void DescribeChain_UntrustedSelfSignedRoot_ListsCertificateAndStatus()
    {
        // Arrange
        using X509Certificate2 root = TestCertificates.CreateRootCa("CN=Proxy Root", Now.AddYears(-1), Now.AddYears(5));
        using var chain = new X509Chain();
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.VerificationTime = Now.UtcDateTime;
        chain.Build(root);

        // Act
        var description = TlsDiagnostics.DescribeChain(root, chain);

        // Assert
        Assert.Contains("[0] CN=Proxy Root, issued by CN=Proxy Root", description);
        Assert.Contains(root.Thumbprint, description);
        Assert.Contains(nameof(X509ChainStatusFlags.UntrustedRoot), description);
    }

    [Fact]
    public void ShouldLog_DifferentSignature_Logs()
    {
        // Arrange
        _diagnostics.ShouldLog("untrusted");

        // Act
        var other = _diagnostics.ShouldLog("revocation unknown");

        // Assert
        Assert.True(other);
    }

    [Fact]
    public void ShouldLog_SameSignatureAfterInterval_LogsAgain()
    {
        // Arrange
        _diagnostics.ShouldLog("untrusted");
        _timeProvider.Advance(TlsDiagnostics.RepeatInterval);

        // Act
        var again = _diagnostics.ShouldLog("untrusted");

        // Assert
        Assert.True(again);
    }

    [Fact]
    public void ShouldLog_SameSignatureWithinInterval_LogsOnce()
    {
        // Act
        var first = _diagnostics.ShouldLog("untrusted");
        _timeProvider.Advance(TlsDiagnostics.RepeatInterval - TimeSpan.FromSeconds(1));
        var second = _diagnostics.ShouldLog("untrusted");

        // Assert
        Assert.True(first);
        Assert.False(second);
    }
}
