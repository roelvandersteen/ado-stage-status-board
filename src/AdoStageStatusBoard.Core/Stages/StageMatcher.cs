using AdoStageStatusBoard.Core.Models;

namespace AdoStageStatusBoard.Core.Stages;

/// <summary>
/// Finds the stage for an environment and region in a build timeline. Stage names follow
/// <c>{environment}-{region}</c>, but separators are ignored entirely (<c>Dev-WE</c>, <c>Dev_WE</c> and
/// <c>DevWE</c> are the same stage) and so is case. A stage named after the environment alone means
/// <see cref="Region.WE" />, and is only used when no explicit WE stage exists.
/// </summary>
public static class StageMatcher
{
    public static TimelineRecord? Find(IEnumerable<TimelineRecord> records, DeploymentEnvironment environment, Region region)
    {
        List<TimelineRecord> stages = records
            .Where(record => record.Type == TimelineRecordTypes.Stage)
            .OrderBy(record => record.Order ?? int.MaxValue)
            .ToList();

        string environmentKey = Normalize(environment.ToString());
        TimelineRecord? match = stages.FirstOrDefault(stage => Matches(stage, environmentKey + Normalize(region.ToString())));

        if (match is null && region == Region.WE)
        {
            match = stages.FirstOrDefault(stage => Matches(stage, environmentKey));
        }

        return match;
    }

    /// <summary>Reduces a stage name to its letters and digits, upper-cased, so separators and case never matter.</summary>
    internal static string Normalize(string? value) =>
        value is null ? string.Empty : string.Concat(value.Where(char.IsLetterOrDigit)).ToUpperInvariant();

    private static bool Matches(TimelineRecord stage, string key) =>
        Normalize(stage.Name) == key || Normalize(stage.Identifier) == key;
}
