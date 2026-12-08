using AdoStageStatusBoard.Core.Models;

namespace AdoStageStatusBoard.Core.Parsing;

/// <summary>
///     Parses Azure DevOps pipeline and run URLs, on both the <c>dev.azure.com/{org}</c> host and the legacy
///     <c>{org}.visualstudio.com</c> host (optionally with <c>/DefaultCollection</c>).
/// </summary>
public static class AdoUrlParser
{
    private const string DevAzureHost = "dev.azure.com";
    private const string VisualStudioHostSuffix = ".visualstudio.com";
    private const string DefaultCollection = "DefaultCollection";
    private const string BuildSegment = "_build";
    private const string BuildIdParameter = "buildId";
    private const string DefinitionIdParameter = "definitionId";

    public static AdoUrlParseResult Parse(string input)
    {
        var trimmed = input.Trim();

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            return AdoUrlParseResult.Failed(trimmed, "Not an https URL.");
        }

        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToArray();

        if (!TrySplitCollection(uri, segments, out Uri collectionUri, out var rest))
        {
            return AdoUrlParseResult.Failed(trimmed, "Not an Azure DevOps URL.");
        }

        if (rest.Length < 2 || !string.Equals(rest[1], BuildSegment, StringComparison.OrdinalIgnoreCase))
        {
            return AdoUrlParseResult.Failed(trimmed, "Not a pipeline or pipeline run URL.");
        }

        var project = rest[0];
        var query = ParseQuery(uri.Query);

        if (TryGetPositiveInt(query, BuildIdParameter, out var buildId))
        {
            return AdoUrlParseResult.Parsed(trimmed, new RunReference(collectionUri, project, buildId));
        }

        if (TryGetPositiveInt(query, DefinitionIdParameter, out var definitionId))
        {
            return AdoUrlParseResult.Parsed(trimmed, new PipelineReference(collectionUri, project, definitionId));
        }

        return AdoUrlParseResult.Failed(trimmed, "The URL has neither a buildId nor a definitionId.");
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = pair.IndexOf('=');
            if (separator <= 0)
            {
                continue;
            }

            var key = Uri.UnescapeDataString(pair[..separator]);
            result.TryAdd(key, Uri.UnescapeDataString(pair[(separator + 1)..]));
        }

        return result;
    }

    private static bool TryGetPositiveInt(Dictionary<string, string> query, string name, out int value)
    {
        value = 0;
        return query.TryGetValue(name, out var raw) && int.TryParse(raw, out value) && value > 0;
    }

    private static bool TrySplitCollection(Uri uri, string[] segments, out Uri collectionUri, out string[] rest)
    {
        var host = uri.Host.ToLowerInvariant();

        if (host == DevAzureHost && segments.Length > 0)
        {
            collectionUri = new Uri($"https://{DevAzureHost}/{Uri.EscapeDataString(segments[0])}/");
            rest = segments[1..];
            return true;
        }

        if (host.EndsWith(VisualStudioHostSuffix, StringComparison.Ordinal) && host.Length > VisualStudioHostSuffix.Length)
        {
            var hasDefaultCollection = segments.Length > 0 && string.Equals(segments[0], DefaultCollection, StringComparison.OrdinalIgnoreCase);
            collectionUri = new Uri(hasDefaultCollection ? $"https://{host}/{DefaultCollection}/" : $"https://{host}/");
            rest = hasDefaultCollection ? segments[1..] : segments;
            return true;
        }

        collectionUri = null!;
        rest = [];
        return false;
    }
}
