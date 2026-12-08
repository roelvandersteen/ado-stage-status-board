using System.Net.Security;
using AdoStageStatusBoard.Core.Models;
using AdoStageStatusBoard.Core.Parsing;
using AdoStageStatusBoard.Web.Ado;
using AdoStageStatusBoard.Web.Tls;

namespace AdoStageStatusBoard.Web.Check;

internal enum CheckOutcome
{
    Ok,
    Failed,
    Skipped
}

/// <summary>One line of the check report, with optional indented details.</summary>
internal sealed record CheckLine(CheckOutcome Outcome, string Text, IReadOnlyList<string> Details)
{
    public static CheckLine Failed(string text, params IReadOnlyList<string> details)
    {
        return new CheckLine(CheckOutcome.Failed, text, details);
    }

    public static CheckLine Ok(string text, params IReadOnlyList<string> details)
    {
        return new CheckLine(CheckOutcome.Ok, text, details);
    }

    public static CheckLine Skipped(string text)
    {
        return new CheckLine(CheckOutcome.Skipped, text, []);
    }
}

/// <summary>
///     <c>--check [url]</c>: verifies the setup with the same services the board uses, then exits. It checks the extra
///     trusted certificates, makes a TLS connection to Azure DevOps and, given a run or pipeline URL, reads it with the
///     personal access token. Exit code 0 when everything works, 1 when a check fails, 2 for a URL that cannot be used.
/// </summary>
internal sealed class SetupCheck(TrustStoreInspector trustStoreInspector, IAdoClient adoClient, IConfiguration configuration)
{
    internal const string Argument = "--check";
    internal const int SuccessExitCode = 0;
    internal const int FailureExitCode = 1;
    internal const int UsageExitCode = 2;

    internal static readonly Uri DefaultAzureDevOpsUri = new("https://dev.azure.com/");
    private static readonly TimeSpan TlsTimeout = TimeSpan.FromSeconds(15);

    public async Task<int> RunAsync(string? url, TextWriter output, CancellationToken cancellationToken)
    {
        AdoReference? reference = null;
        if (url is not null)
        {
            AdoUrlParseResult parsed = AdoUrlParser.Parse(url);
            if (!parsed.Success)
            {
                await output.WriteLineAsync($"Cannot check {url}: {parsed.Error}");
                return UsageExitCode;
            }

            reference = parsed.Reference;
        }

        await output.WriteLineAsync($"Stage Status Board {AppVersion.Current} setup check");
        await output.WriteLineAsync();

        List<CheckLine> lines = [.. CheckTrustedCertificates()];
        Uri tlsTarget = reference?.CollectionUri ?? DefaultAzureDevOpsUri;
        CheckLine tls = await CheckTlsAsync(tlsTarget, cancellationToken);
        lines.Add(tls);
        lines.AddRange(tls.Outcome == CheckOutcome.Failed
            ? [CheckLine.Skipped("Personal access token: not checked, because the TLS connection failed.")]
            : await CheckPatAsync(reference, cancellationToken));

        foreach (CheckLine line in lines)
        {
            await WriteAsync(output, line);
        }

        var failures = lines.Count(line => line.Outcome == CheckOutcome.Failed);
        await output.WriteLineAsync();
        await output.WriteLineAsync(failures == 0 ? "All checks passed." : $"{failures} check(s) failed.");
        return failures == 0 ? SuccessExitCode : FailureExitCode;
    }

    internal async Task<IReadOnlyList<CheckLine>> CheckPatAsync(AdoReference? reference, CancellationToken cancellationToken)
    {
        var pat = configuration[$"{AzureDevOpsOptions.SectionName}:{nameof(AzureDevOpsOptions.Pat)}"];
        if (string.IsNullOrWhiteSpace(pat))
        {
            return
            [
                reference is null
                    ? CheckLine.Skipped("Personal access token: none configured.")
                    : CheckLine.Failed("Personal access token: none configured (AzureDevOps:Pat). See docs/running.md.")
            ];
        }

        if (AdoServiceCollectionExtensions.DescribePatProblem(pat) is { } problem)
        {
            return [CheckLine.Failed($"Personal access token: it {problem}.")];
        }

        if (reference is null)
        {
            return [CheckLine.Skipped($"Personal access token: not checked; pass a run or pipeline URL ({Argument} <url>).")];
        }

        try
        {
            var name = reference switch
            {
                RunReference run => DescribeRun(await adoClient.GetRunAsync(run, cancellationToken)),
                PipelineReference pipeline => await adoClient.GetLatestMainRunAsync(pipeline, cancellationToken) is { } latest
                    ? DescribeRun(latest)
                    : $"pipeline {pipeline.DefinitionId} (no run on main yet)",
                _ => throw new InvalidOperationException($"Unsupported reference {reference.GetType().Name}.")
            };
            return [CheckLine.Ok($"Personal access token: can read {name}.")];
        }
        catch (AdoRequestException exception)
        {
            return [CheckLine.Failed($"Personal access token: {exception.Message}")];
        }
    }

    /// <summary>An unauthenticated request: any HTTP answer proves the TLS connection is trusted.</summary>
    internal static async Task<CheckLine> CheckTlsAsync(Uri target, CancellationToken cancellationToken)
    {
        string? chain = null;
        var policyErrors = SslPolicyErrors.None;

        using var handler = new SocketsHttpHandler();
        handler.AllowAutoRedirect = false;
        handler.SslOptions.RemoteCertificateValidationCallback = (_, certificate, x509Chain, errors) =>
        {
            chain = TlsDiagnostics.DescribeChain(certificate, x509Chain);
            policyErrors = errors;
            return errors == SslPolicyErrors.None;
        };
        // ReSharper disable once ShortLivedHttpClient -- The check runs once and exits; no need to reuse the client.
        using var client = new HttpClient(handler);
        client.Timeout = TlsTimeout;
        var host = target.Host;

        try
        {
            using HttpResponseMessage response = await client.GetAsync(new Uri(target.GetLeftPart(UriPartial.Authority)), cancellationToken);
            return CheckLine.Ok($"TLS connection to {host}: trusted.", SplitChain(chain));
        }
        catch (HttpRequestException exception) when (TlsDiagnostics.IsSecureConnectionFailure(exception))
        {
            var reason = policyErrors == SslPolicyErrors.None ? exception.GetBaseException().Message : $"certificate rejected ({policyErrors})";
            return CheckLine.Failed($"TLS connection to {host}: {reason}. See docs/running.md.", SplitChain(chain));
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return CheckLine.Failed($"TLS connection to {host}: could not connect ({exception.GetBaseException().Message}).");
        }
    }

    internal IReadOnlyList<CheckLine> CheckTrustedCertificates()
    {
        var certDir = Environment.GetEnvironmentVariable(TrustStoreInspector.CertDirVariable);
        var certFile = Environment.GetEnvironmentVariable(TrustStoreInspector.CertFileVariable);

        if (string.IsNullOrWhiteSpace(certDir) && string.IsNullOrWhiteSpace(certFile))
        {
            return
            [
                CheckLine.Skipped(
                    $"Extra trusted certificates: none configured ({TrustStoreInspector.CertDirVariable}, {TrustStoreInspector.CertFileVariable}).")
            ];
        }

        if (!OperatingSystem.IsLinux())
        {
            return
            [
                CheckLine.Skipped(
                    $"Extra trusted certificates: {TrustStoreInspector.CertDirVariable} and {TrustStoreInspector.CertFileVariable} are only used on Linux.")
            ];
        }

        return DescribeTrustStore(trustStoreInspector.Inspect(certDir, certFile));
    }

    internal static IReadOnlyList<CheckLine> DescribeTrustStore(IReadOnlyList<CertificateFileReport> reports)
    {
        if (reports.Count == 0)
        {
            return [CheckLine.Skipped($"Extra trusted certificates: only {TrustStoreInspector.SystemCertDirectory} is configured.")];
        }

        var lines = new List<CheckLine>();
        foreach (CertificateFileReport report in reports)
        {
            if (report.Problem is not null)
            {
                lines.Add(CheckLine.Failed($"Extra trusted certificates: {report.Path} {report.Problem}."));
                continue;
            }

            var checkLines = from certificate in report.Certificates
                             let text = $"Extra trusted certificate {certificate.Subject} from {report.Path}"
                             let details = (List<string>)
                                 [$"valid until {certificate.NotAfter.UtcDateTime:yyyy-MM-dd}, thumbprint {certificate.Thumbprint}", .. certificate.Problems]
                             select certificate.Problems.Count == 0 ? CheckLine.Ok(text, details) : CheckLine.Failed(text, details);
            lines.AddRange(checkLines);
        }

        return lines;
    }

    /// <summary>Splits <c>--check [url]</c> off the arguments; the rest goes to the host.</summary>
    internal static (bool Enabled, string? Url, string[] HostArguments) ParseArguments(string[] args)
    {
        var index = Array.IndexOf(args, Argument);
        if (index < 0)
        {
            return (false, null, args);
        }

        var hasUrl = index + 1 < args.Length && !args[index + 1].StartsWith('-');
        var url = hasUrl ? args[index + 1] : null;
        string[] rest = [.. args.Take(index), .. args.Skip(index + (hasUrl ? 2 : 1))];
        return (true, url, rest);
    }

    private static string DescribeRun(RunInfo run)
    {
        return $"{run.DefinitionName} run {run.BuildNumber}";
    }

    private static string[] SplitChain(string? chain)
    {
        return chain is null ? [] : [.. chain.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
    }

    private static async Task WriteAsync(TextWriter output, CheckLine line)
    {
        var marker = line.Outcome switch
        {
            CheckOutcome.Ok => "[ok]  ",
            CheckOutcome.Failed => "[FAIL]",
            _ => "[skip]"
        };
        await output.WriteLineAsync($"{marker} {line.Text}");
        foreach (var detail in line.Details)
        {
            await output.WriteLineAsync($"         {detail}");
        }
    }
}
