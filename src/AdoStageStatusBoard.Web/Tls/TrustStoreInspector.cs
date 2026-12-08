using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace AdoStageStatusBoard.Web.Tls;

/// <summary>A certificate file from <c>SSL_CERT_DIR</c> or <c>SSL_CERT_FILE</c>: its certificates, or why it is unusable.</summary>
internal sealed record CertificateFileReport(string Path, IReadOnlyList<CertificateReport> Certificates, string? Problem);

/// <summary>One certificate found in a trusted file, and what may stop it from having the intended effect.</summary>
internal sealed record CertificateReport(string Subject, string Thumbprint, DateTimeOffset NotAfter, IReadOnlyList<string> Problems);

/// <summary>
///     Logs at startup the extra certificates the container is told to trust through <c>SSL_CERT_DIR</c> and
///     <c>SSL_CERT_FILE</c>, and warns about files that cannot work. It only reports: .NET reads these variables itself.
///     The image's own system folder is not listed.
/// </summary>
public sealed class TrustStoreInspector(TimeProvider timeProvider, ILogger<TrustStoreInspector> logger)
{
    internal const string CertDirVariable = "SSL_CERT_DIR";
    internal const string CertFileVariable = "SSL_CERT_FILE";
    internal const string SystemCertDirectory = "/etc/ssl/certs";
    private const string PemCertificateHeader = "-----BEGIN CERTIFICATE-----";

    public void LogTrustConfiguration()
    {
        var certDir = Environment.GetEnvironmentVariable(CertDirVariable);
        var certFile = Environment.GetEnvironmentVariable(CertFileVariable);

        if (string.IsNullOrWhiteSpace(certDir) && string.IsNullOrWhiteSpace(certFile))
        {
            logger.LogDebug("Neither {CertDirVariable} nor {CertFileVariable} is set: only the system trust store is used.",
                CertDirVariable,
                CertFileVariable);
            return;
        }

        if (!OperatingSystem.IsLinux())
        {
            logger.LogWarning("{CertDirVariable} and {CertFileVariable} are only used on Linux and are ignored here.",
                CertDirVariable,
                CertFileVariable);
            return;
        }

        foreach (CertificateFileReport report in Inspect(certDir, certFile))
        {
            Log(report);
        }
    }

    internal static CertificateReport Describe(X509Certificate2 certificate, DateTimeOffset now)
    {
        var notBefore = new DateTimeOffset(certificate.NotBefore);
        var notAfter = new DateTimeOffset(certificate.NotAfter);
        List<string> problems = [];

        if (notAfter < now)
        {
            problems.Add($"expired on {notAfter.UtcDateTime:yyyy-MM-dd}");
        }

        if (notBefore > now)
        {
            problems.Add($"is not valid before {notBefore.UtcDateTime:yyyy-MM-dd}");
        }

        if (!certificate.Extensions.OfType<X509BasicConstraintsExtension>().Any(constraints => constraints.CertificateAuthority))
        {
            problems.Add("is not a CA certificate; the proxy's root CA is expected here");
        }

        if (!certificate.SubjectName.RawData.AsSpan().SequenceEqual(certificate.IssuerName.RawData))
        {
            problems.Add($"is not a root certificate: it is issued by {certificate.Issuer}, which must be trusted as well");
        }

        return new CertificateReport(certificate.Subject, certificate.Thumbprint, notAfter, problems);
    }

    internal IReadOnlyList<CertificateFileReport> Inspect(string? certDir, string? certFile)
    {
        var reports = new List<CertificateFileReport>();

        foreach (var directory in (certDir ?? string.Empty).Split(Path.PathSeparator,
                     StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (directory.TrimEnd('/') != SystemCertDirectory)
            {
                reports.AddRange(InspectDirectory(directory));
            }
        }

        // SSL_CERT_FILE may point into one of those folders; report each file once.
        if (!string.IsNullOrWhiteSpace(certFile) && !reports.Any(report => PathsEqual(report.Path, certFile)))
        {
            reports.Add(File.Exists(certFile) ? InspectFile(certFile) : new CertificateFileReport(certFile, [], "does not exist"));
        }

        return reports;
    }

    internal CertificateFileReport InspectFile(string path)
    {
        var certificates = new X509Certificate2Collection();
        try
        {
            var text = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(text))
            {
                return new CertificateFileReport(path, [], "is empty");
            }

            if (text.Contains(PemCertificateHeader, StringComparison.Ordinal))
            {
                certificates.ImportFromPem(text);
            }
            else
            {
                certificates.Add(X509CertificateLoader.LoadCertificateFromFile(path));
            }
        }
        catch (Exception exception) when (exception is CryptographicException or IOException or UnauthorizedAccessException)
        {
            return new CertificateFileReport(path, [], $"cannot be read as a certificate: {exception.Message}");
        }

        if (certificates.Count == 0)
        {
            return new CertificateFileReport(path, [], "contains no certificates");
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        List<CertificateReport> reports = [.. certificates.Select(certificate => Describe(certificate, now))];
        foreach (X509Certificate2 certificate in certificates)
        {
            certificate.Dispose();
        }

        return new CertificateFileReport(path, reports, null);
    }

    private IEnumerable<CertificateFileReport> InspectDirectory(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return [new CertificateFileReport(directory, [], "does not exist; check the volume mount")];
        }

        string[] files;
        try
        {
            files = Directory.GetFiles(directory);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [new CertificateFileReport(directory, [], $"cannot be read: {exception.Message}")];
        }

        return files.Length == 0
            ? [new CertificateFileReport(directory, [], "is empty; check the volume mount")]
            : files.Order(StringComparer.Ordinal).Select(InspectFile).ToList();
    }

    private void Log(CertificateFileReport report)
    {
        if (report.Problem is not null)
        {
            logger.LogWarning("Extra trusted certificates: {Path} {Problem}.", report.Path, report.Problem);
            return;
        }

        foreach (CertificateReport certificate in report.Certificates)
        {
            logger.LogInformation("Extra trusted certificate {Subject} from {Path}, valid until {NotAfter:yyyy-MM-dd}, thumbprint {Thumbprint}.",
                certificate.Subject,
                report.Path,
                certificate.NotAfter.UtcDateTime,
                certificate.Thumbprint);

            foreach (var problem in certificate.Problems)
            {
                logger.LogWarning("Extra trusted certificate {Subject} from {Path} {Problem}.", certificate.Subject, report.Path, problem);
            }
        }
    }

    private static bool PathsEqual(string first, string second)
    {
        return string.Equals(Path.GetFullPath(first),
            Path.GetFullPath(second),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }
}
