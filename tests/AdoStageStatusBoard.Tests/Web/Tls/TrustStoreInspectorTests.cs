using System.Security.Cryptography.X509Certificates;
using AdoStageStatusBoard.Web.Tls;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AdoStageStatusBoard.Tests.Web.Tls;

public sealed class TrustStoreInspectorTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 10, 0, 0, TimeSpan.Zero);

    private readonly string _directory = Directory.CreateTempSubdirectory("trust-store-tests-").FullName;
    private readonly TrustStoreInspector _inspector = new(new FakeTimeProvider(Now), NullLogger<TrustStoreInspector>.Instance);

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void Inspect_ValidRootCaInDirectory_ReportsItWithoutProblems()
    {
        // Arrange
        using X509Certificate2 root = TestCertificates.CreateRootCa("CN=Proxy Root", Now.AddYears(-1), Now.AddYears(5));
        WritePem("proxy-root.pem", root);

        // Act
        IReadOnlyList<CertificateFileReport> reports = _inspector.Inspect(_directory, null);

        // Assert
        CertificateFileReport report = Assert.Single(reports);
        Assert.Null(report.Problem);
        CertificateReport certificate = Assert.Single(report.Certificates);
        Assert.Equal("CN=Proxy Root", certificate.Subject);
        Assert.Equal(root.Thumbprint, certificate.Thumbprint);
        Assert.Empty(certificate.Problems);
    }

    [Fact]
    public void Inspect_SystemDirectoryInList_SkipsIt()
    {
        // Arrange
        using X509Certificate2 root = TestCertificates.CreateRootCa("CN=Proxy Root", Now.AddYears(-1), Now.AddYears(5));
        WritePem("proxy-root.pem", root);

        // Act
        IReadOnlyList<CertificateFileReport> reports = _inspector.Inspect($"{TrustStoreInspector.SystemCertDirectory}{Path.PathSeparator}{_directory}", null);

        // Assert
        Assert.Equal(Path.Combine(_directory, "proxy-root.pem"), Assert.Single(reports).Path);
    }

    [Fact]
    public void Inspect_SeveralCertificatesInOneFile_ReportsEach()
    {
        // Arrange
        using X509Certificate2 first = TestCertificates.CreateRootCa("CN=First Root", Now.AddYears(-1), Now.AddYears(5));
        using X509Certificate2 second = TestCertificates.CreateRootCa("CN=Second Root", Now.AddYears(-1), Now.AddYears(5));
        File.WriteAllText(Path.Combine(_directory, "roots.pem"), first.ExportCertificatePem() + "\n" + second.ExportCertificatePem());

        // Act
        IReadOnlyList<CertificateFileReport> reports = _inspector.Inspect(_directory, null);

        // Assert
        Assert.Equal(["CN=First Root", "CN=Second Root"], Assert.Single(reports).Certificates.Select(certificate => certificate.Subject));
    }

    [Fact]
    public void Inspect_DerEncodedFile_ReadsIt()
    {
        // Arrange
        using X509Certificate2 root = TestCertificates.CreateRootCa("CN=Proxy Root", Now.AddYears(-1), Now.AddYears(5));
        File.WriteAllBytes(Path.Combine(_directory, "proxy-root.cer"), root.RawData);

        // Act
        IReadOnlyList<CertificateFileReport> reports = _inspector.Inspect(_directory, null);

        // Assert
        Assert.Equal("CN=Proxy Root", Assert.Single(Assert.Single(reports).Certificates).Subject);
    }

    [Theory]
    [InlineData("", "is empty")]
    [InlineData("\r\n", "is empty")]
    [InlineData("not a certificate", "cannot be read as a certificate")]
    public void Inspect_UnusableFile_ReportsProblem(string content, string expectedProblem)
    {
        // Arrange
        File.WriteAllText(Path.Combine(_directory, "proxy-root.pem"), content);

        // Act
        IReadOnlyList<CertificateFileReport> reports = _inspector.Inspect(_directory, null);

        // Assert
        CertificateFileReport report = Assert.Single(reports);
        Assert.StartsWith(expectedProblem, report.Problem);
        Assert.Empty(report.Certificates);
    }

    [Fact]
    public void Inspect_EmptyDirectory_ReportsProblem()
    {
        // Act
        IReadOnlyList<CertificateFileReport> reports = _inspector.Inspect(_directory, null);

        // Assert
        Assert.StartsWith("is empty", Assert.Single(reports).Problem);
    }

    [Fact]
    public void Inspect_MissingDirectory_ReportsProblem()
    {
        // Arrange
        string missing = Path.Combine(_directory, "missing");

        // Act
        IReadOnlyList<CertificateFileReport> reports = _inspector.Inspect(missing, null);

        // Assert
        CertificateFileReport report = Assert.Single(reports);
        Assert.Equal(missing, report.Path);
        Assert.StartsWith("does not exist", report.Problem);
    }

    [Fact]
    public void Inspect_CertFile_ReportsItsCertificates()
    {
        // Arrange
        using X509Certificate2 root = TestCertificates.CreateRootCa("CN=Proxy Root", Now.AddYears(-1), Now.AddYears(5));
        string path = WritePem("bundle.pem", root);

        // Act
        IReadOnlyList<CertificateFileReport> reports = _inspector.Inspect(null, path);

        // Assert
        Assert.Equal("CN=Proxy Root", Assert.Single(Assert.Single(reports).Certificates).Subject);
    }

    [Fact]
    public void Inspect_CertFileInsideCertDir_ReportsItOnce()
    {
        // Arrange
        using X509Certificate2 root = TestCertificates.CreateRootCa("CN=Proxy Root", Now.AddYears(-1), Now.AddYears(5));
        string path = WritePem("proxy-root.pem", root);

        // Act
        IReadOnlyList<CertificateFileReport> reports = _inspector.Inspect(_directory, path);

        // Assert
        Assert.Equal(path, Assert.Single(reports).Path);
    }

    [Fact]
    public void Inspect_MissingCertFile_ReportsProblem()
    {
        // Act
        IReadOnlyList<CertificateFileReport> reports = _inspector.Inspect(null, Path.Combine(_directory, "missing.pem"));

        // Assert
        Assert.Equal("does not exist", Assert.Single(reports).Problem);
    }

    [Fact]
    public void Describe_ExpiredRoot_ReportsExpiry()
    {
        // Arrange
        using X509Certificate2 root = TestCertificates.CreateRootCa("CN=Proxy Root", Now.AddYears(-3), Now.AddDays(-1));

        // Act
        CertificateReport report = TrustStoreInspector.Describe(root, Now);

        // Assert
        Assert.StartsWith("expired on", Assert.Single(report.Problems));
    }

    [Fact]
    public void Describe_NotYetValidRoot_ReportsStart()
    {
        // Arrange
        using X509Certificate2 root = TestCertificates.CreateRootCa("CN=Proxy Root", Now.AddDays(1), Now.AddYears(5));

        // Act
        CertificateReport report = TrustStoreInspector.Describe(root, Now);

        // Assert
        Assert.StartsWith("is not valid before", Assert.Single(report.Problems));
    }

    [Fact]
    public void Describe_NonCaCertificate_ReportsIt()
    {
        // Arrange
        using X509Certificate2 leaf = TestCertificates.CreateSelfSignedLeaf("CN=dev.azure.com", Now.AddYears(-1), Now.AddYears(1));

        // Act
        CertificateReport report = TrustStoreInspector.Describe(leaf, Now);

        // Assert
        Assert.StartsWith("is not a CA certificate", Assert.Single(report.Problems));
    }

    [Fact]
    public void Describe_IntermediateCa_ReportsItsIssuer()
    {
        // Arrange
        using X509Certificate2 root = TestCertificates.CreateRootCa("CN=Proxy Root", Now.AddYears(-1), Now.AddYears(5));
        using X509Certificate2 intermediate = TestCertificates.CreateIssuedCa("CN=Proxy Intermediate", root, Now.AddYears(-1), Now.AddYears(2));

        // Act
        CertificateReport report = TrustStoreInspector.Describe(intermediate, Now);

        // Assert
        string problem = Assert.Single(report.Problems);
        Assert.StartsWith("is not a root certificate", problem);
        Assert.Contains("CN=Proxy Root", problem);
    }

    private string WritePem(string fileName, X509Certificate2 certificate)
    {
        string path = Path.Combine(_directory, fileName);
        File.WriteAllText(path, certificate.ExportCertificatePem());
        return path;
    }
}
