namespace AdoStageStatusBoard.Web.Authentication;

internal sealed class AzureDevOpsOptions
{
    public const string SectionName = "AzureDevOps";

    /// <summary>Azure DevOps resource id; its <c>user_impersonation</c> scope is the delegated permission the app registration needs.</summary>
    public const string DefaultScope = "499b84ac-1321-427f-aa17-267ca6975798/user_impersonation";

    public string Scope { get; set; } = DefaultScope;
}
