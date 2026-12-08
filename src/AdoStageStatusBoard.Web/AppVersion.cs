using System.Reflection;

namespace AdoStageStatusBoard.Web;

/// <summary>The app version, which MinVer derives from the latest <c>v*</c> tag at build time.</summary>
internal static class AppVersion
{
    private const string Unknown = "unknown";

    /// <summary>The version without build metadata (the commit hash after <c>+</c>), e.g. <c>0.3.0</c> or <c>0.3.1-alpha.0.2</c>.</summary>
    public static string Current { get; } =
        WithoutMetadata(typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

    internal static string WithoutMetadata(string? informationalVersion)
    {
        return string.IsNullOrWhiteSpace(informationalVersion) ? Unknown : informationalVersion.Split('+', 2)[0];
    }
}
