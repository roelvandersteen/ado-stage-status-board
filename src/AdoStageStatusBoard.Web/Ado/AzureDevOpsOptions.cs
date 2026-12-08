namespace AdoStageStatusBoard.Web.Ado;

/// <summary>The Azure DevOps credential. One personal access token (scope <c>Build: Read</c>) serves the whole board.</summary>
internal sealed class AzureDevOpsOptions
{
    public const string SectionName = "AzureDevOps";

    /// <summary>
    ///     The personal access token. Comes from user-secrets, the environment (<c>AzureDevOps__Pat</c>) or a secret file
    ///     (<c>/run/secrets/AzureDevOps__Pat</c>); never from committed configuration, never logged, never sent to the browser.
    /// </summary>
    public string Pat { get; set; } = string.Empty;
}
