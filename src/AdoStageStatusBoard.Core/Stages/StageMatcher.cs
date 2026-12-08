using AdoStageStatusBoard.Core.Models;

namespace AdoStageStatusBoard.Core.Stages;

/// <summary>
///     Finds the stage for an environment and region in a build timeline. Stage names follow
///     <c>{environment}-{region}</c>, but separators are ignored entirely (<c>Dev-WE</c>, <c>Dev_WE</c> and
///     <c>DevWE</c> are the same stage) and so is case. A stage named after the environment alone means
///     <see cref="Region.WE" />, and is only used when no explicit WE stage exists. A name may start with a
///     prefix, set off by a separator: <c>TCH-Prd-CN3</c> is the Prd CN3 stage and <c>VOD-Prd</c> the bare Prd stage.
/// </summary>
public static class StageMatcher
{
    public static TimelineRecord? Find(IEnumerable<TimelineRecord> records, DeploymentEnvironment environment, Region region)
    {
        var stages = records.Where(record => record.Type == TimelineRecordTypes.Stage).OrderBy(record => record.Order ?? int.MaxValue).ToList();

        var environmentKey = Normalize(environment.ToString());
        TimelineRecord? match = stages.FirstOrDefault(stage => Matches(stage, environmentKey + Normalize(region.ToString())));

        if (match is null && region == Region.WE)
        {
            match = stages.FirstOrDefault(stage => Matches(stage, environmentKey));
        }

        return match;
    }

    /// <summary>
    ///     True when the whole name, or the part after a prefix, reduces to <paramref name="key" />. The prefix must end in a
    ///     separator, so <c>TCH-Prd</c> matches <c>PRD</c> but <c>TCHPrd</c> does not.
    /// </summary>
    internal static bool MatchesName(string? name, string key)
    {
        if (name is null)
        {
            return false;
        }

        if (Normalize(name) == key)
        {
            return true;
        }

        for (var i = 1; i < name.Length; i++)
        {
            if (!char.IsLetterOrDigit(name[i - 1]) && char.IsLetterOrDigit(name[i]) && Normalize(name[i..]) == key)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Reduces a stage name to its letters and digits, upper-cased, so separators and case never matter.</summary>
    internal static string Normalize(string? value)
    {
        return value is null ? string.Empty : string.Concat(value.Where(char.IsLetterOrDigit)).ToUpperInvariant();
    }

    private static bool Matches(TimelineRecord stage, string key)
    {
        return MatchesName(stage.Name, key) || MatchesName(stage.Identifier, key);
    }
}
