using AdoStageStatusBoard.Core.Models;
using AdoStageStatusBoard.Core.Parsing;
using AdoStageStatusBoard.Core.Stages;
using AdoStageStatusBoard.Web.Ado;
using AdoStageStatusBoard.Web.Refresh;
using Microsoft.AspNetCore.Http.HttpResults;

namespace AdoStageStatusBoard.Web.Endpoints;

internal static class BoardEndpoints
{
    internal const int MaxUrls = 100;
    internal const int MaxUrlLength = 2048;
    internal const string DuplicateMessage = "This run is already on the board.";

    public static IEndpointRouteBuilder MapBoardEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // POST with a JSON body rather than GET: a request makes the server poll Azure DevOps, which another site must not
        // be able to trigger. A cross-site JSON POST needs a CORS preflight, which this app never grants.
        endpoints.MapPost(BoardPaths.Api + "/board", GetBoard);
        return endpoints;
    }

    private static Results<Ok<BoardResponse>, BadRequest<string>> GetBoard(BoardRequest request, RunTracker runTracker, AdoRateLimitTracker rateLimitTracker,
        AdoConnectionMonitor connectionMonitor, TimeProvider timeProvider)
    {
        IReadOnlyList<string> urls = request.Urls ?? [];
        if (urls.Count > MaxUrls || urls.Any(url => url is null || url.Length > MaxUrlLength))
        {
            return TypedResults.BadRequest($"At most {MaxUrls} URLs of at most {MaxUrlLength} characters.");
        }

        DateTimeOffset now = timeProvider.GetUtcNow();

        List<AdoUrlParseResult> parsed = urls.Where(url => !string.IsNullOrWhiteSpace(url)).Select(AdoUrlParser.Parse).ToList();
        var seen = new HashSet<string>();
        var unique = new List<AdoReference>();
        foreach (AdoUrlParseResult result in parsed.Where(result => result.Success))
        {
            if (seen.Add(result.Reference!.Key))
            {
                unique.Add(result.Reference);
            }
        }

        Dictionary<string, TrackedRunView> views = runTracker.Track(unique).ToDictionary(view => view.Reference.Key);

        var emitted = new HashSet<string>();
        var runs = parsed.Select(result =>
        {
            if (!result.Success)
            {
                return Rejected(result.Input, result.Error);
            }

            return emitted.Add(result.Reference.Key) ? ToView(result.Input, views[result.Reference.Key]) : Rejected(result.Input, DuplicateMessage);
        }).ToList();

        AdoThrottleStatus throttle = rateLimitTracker.GetStatus();
        ThrottleView? throttleView = throttle.IsThrottled(now) ? new ThrottleView(throttle.PausedUntil, throttle.SlowdownFactor, throttle.Resource) : null;
        ConnectionView? connectionView = connectionMonitor.GetStatus() is { } connection
            ? new ConnectionView(connection.Problem, connection.Message, connection.Since, connection.RetryAt)
            : null;
        return TypedResults.Ok(new BoardResponse(now, AppVersion.Current, throttleView, connectionView, runs));
    }

    internal static BoardRunView ToView(string input, TrackedRunView view)
    {
        RunSnapshot? snapshot = view.Snapshot;
        string fallbackUrl = view.Reference switch
        {
            RunReference run => run.WebUri.AbsoluteUri,
            PipelineReference pipeline => pipeline.WebUri.AbsoluteUri,
            _ => view.Reference.ProjectUri.AbsoluteUri
        };

        return new BoardRunView(
            input,
            snapshot is not null || view.Error is not null,
            snapshot?.Run.WebUri.AbsoluteUri ?? fallbackUrl,
            snapshot?.Info.DefinitionName,
            snapshot?.Info.BuildNumber,
            snapshot?.Info.SourceBranch,
            snapshot?.Info.Status,
            snapshot?.FetchedAt,
            view.Error?.Message,
            view.Error?.IsConnectionProblem ?? false,
            snapshot is null ? null : EvaluateAll(snapshot.Records));
    }

    /// <summary>Evaluates every environment/region combination, keyed <c>{Environment}-{Region}</c>.</summary>
    internal static Dictionary<string, StageView> EvaluateAll(IReadOnlyList<TimelineRecord> records)
    {
        TimelineRecord[] all = [.. records];
        var stages = new Dictionary<string, StageView>();

        foreach (DeploymentEnvironment environment in Enum.GetValues<DeploymentEnvironment>())
        {
            foreach (Region region in Enum.GetValues<Region>())
            {
                StageEvaluation evaluation = StageStateMapper.Evaluate(all, environment, region);
                stages[$"{environment}-{region}"] = new StageView(evaluation.State, evaluation.Stage?.Name, evaluation.Stage?.StartTime,
                    evaluation.Stage?.FinishTime);
            }
        }

        return stages;
    }

    private static BoardRunView Rejected(string input, string error) => new(input, true, null, null, null, null, null, null, error, false, null);
}
