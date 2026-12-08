using System.Collections.Concurrent;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace AdoStageStatusBoard.Web.Tls;

/// <summary>
///     Explains failed TLS connections to Azure DevOps in the log: which certificate chain the server presented and why it
///     was rejected. It only observes; the trust decision stays the platform's. The same failure is logged at most once per
///     <see cref="RepeatInterval" />, because every tracked run hits it on every refresh.
/// </summary>
public sealed class TlsDiagnostics(TimeProvider timeProvider, ILogger<TlsDiagnostics> logger)
{
    private const string UnknownHost = "(unknown host)";
    internal static readonly TimeSpan RepeatInterval = TimeSpan.FromMinutes(15);

    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastLogged = new();

    /// <summary>The chain as built from the server's certificates, from the server's own certificate up, with each element's status.</summary>
    internal static string DescribeChain(X509Certificate? certificate, X509Chain? chain)
    {
        var description = new StringBuilder();

        if (chain is null || chain.ChainElements.Count == 0)
        {
            description.Append(certificate is null
                ? " The server presented no certificate."
                : $" Server certificate: {certificate.Subject}, issued by {certificate.Issuer}.");
            return description.ToString();
        }

        if (chain.ChainStatus.Length > 0)
        {
            description.Append(" Chain status: ").AppendJoin("; ", chain.ChainStatus.Select(DescribeStatus)).Append('.');
        }

        for (var index = 0; index < chain.ChainElements.Count; index++)
        {
            X509ChainElement element = chain.ChainElements[index];
            X509Certificate2 elementCertificate = element.Certificate;
            description.AppendLine()
                .Append($"  [{index}] {elementCertificate.Subject}, issued by {elementCertificate.Issuer}, ")
                .Append($"valid until {elementCertificate.NotAfter.ToUniversalTime():yyyy-MM-dd}, thumbprint {elementCertificate.Thumbprint}");

            if (element.ChainElementStatus.Length > 0)
            {
                description.Append(": ").AppendJoin(", ", element.ChainElementStatus.Select(status => status.Status));
            }
        }

        return description.ToString();
    }

    internal static bool IsSecureConnectionFailure(HttpRequestException exception)
    {
        return exception.HttpRequestError == HttpRequestError.SecureConnectionError || exception.InnerException is AuthenticationException;
    }

    /// <summary>Logs a failed secure connection with its full exception.</summary>
    internal void ReportFailure(HttpRequestException exception)
    {
        if (ShouldLog(exception.GetBaseException().Message))
        {
            logger.LogWarning(exception,
                "The secure connection to Azure DevOps failed. See docs/running.md if you are behind a TLS-inspecting proxy.");
        }
    }

    /// <summary>True when this failure was not logged within <see cref="RepeatInterval" />.</summary>
    internal bool ShouldLog(string signature)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        var shouldLog = false;
        _lastLogged.AddOrUpdate(signature,
            _ =>
            {
                shouldLog = true;
                return now;
            },
            (_, last) =>
            {
                shouldLog = now - last >= RepeatInterval;
                return shouldLog ? now : last;
            });
        return shouldLog;
    }

    /// <summary>A <see cref="RemoteCertificateValidationCallback" /> that accepts exactly what the default validation accepts.</summary>
    internal bool ValidateServerCertificate(object sender, X509Certificate? certificate, X509Chain? chain, SslPolicyErrors policyErrors)
    {
        if (policyErrors == SslPolicyErrors.None)
        {
            return true;
        }

        var host = (sender as SslStream)?.TargetHostName is { Length: > 0 } targetHost ? targetHost : UnknownHost;
        var chainDescription = DescribeChain(certificate, chain);
        if (ShouldLog($"{host}|{policyErrors}|{chainDescription}"))
        {
            logger.LogWarning("The TLS certificate of {Host} was rejected ({PolicyErrors}).{ChainDescription}",
                host,
                policyErrors,
                chainDescription);
        }

        return false;
    }

    private static string DescribeStatus(X509ChainStatus status)
    {
        return string.IsNullOrWhiteSpace(status.StatusInformation) ? $"{status.Status}" : $"{status.Status} ({status.StatusInformation.Trim()})";
    }
}
