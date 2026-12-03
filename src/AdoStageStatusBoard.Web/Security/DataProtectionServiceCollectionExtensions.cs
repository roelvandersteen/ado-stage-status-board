using Microsoft.AspNetCore.DataProtection;

namespace AdoStageStatusBoard.Web.Security;

internal static class DataProtectionServiceCollectionExtensions
{
    private const string KeysDirectoryKey = "DataProtection:KeysDirectory";
    private const string ApplicationName = "ado-stage-status-board";

    /// <summary>
    /// Data protection keys encrypt the session cookie. Without <c>DataProtection:KeysDirectory</c> they live inside the
    /// container and a restart signs everyone out; with it (a mounted volume) sessions survive restarts.
    /// </summary>
    public static IServiceCollection AddBoardDataProtection(this IServiceCollection services, IConfiguration configuration)
    {
        IDataProtectionBuilder builder = services.AddDataProtection().SetApplicationName(ApplicationName);

        if (configuration[KeysDirectoryKey] is { Length: > 0 } directory)
        {
            builder.PersistKeysToFileSystem(new DirectoryInfo(directory));
        }

        return services;
    }
}
