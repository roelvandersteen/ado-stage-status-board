namespace AdoStageStatusBoard.Core.Models;

/// <summary>A pipeline or run in an Azure DevOps project, parsed from a URL pasted by the user.</summary>
/// <param name="CollectionUri">
///     Organization root including a trailing slash, e.g. <c>https://dev.azure.com/contoso/</c> or
///     <c>https://contoso.visualstudio.com/</c>. REST API paths are relative to it.
/// </param>
/// <param name="Project">Project name, unescaped.</param>
public abstract record AdoReference(Uri CollectionUri, string Project)
{
    /// <summary>A stable key that identifies the same pipeline or run regardless of URL spelling.</summary>
    public abstract string Key { get; }

    protected string KeyPrefix => $"{CollectionUri.AbsoluteUri.ToLowerInvariant()}{Project.ToLowerInvariant()}";

    /// <summary>Base for project-scoped REST calls, e.g. <c>https://dev.azure.com/contoso/My%20Project/</c>.</summary>
    public Uri ProjectUri => new(CollectionUri, Uri.EscapeDataString(Project) + "/");
}

/// <summary>A single pipeline run (a build).</summary>
public sealed record RunReference(Uri CollectionUri, string Project, int BuildId) : AdoReference(CollectionUri, Project)
{
    public override string Key => $"{KeyPrefix}/run/{BuildId}";

    /// <summary>The run's results page in the Azure DevOps web UI.</summary>
    public Uri WebUri => new(ProjectUri, $"_build/results?buildId={BuildId}");
}

/// <summary>A pipeline definition; the board follows its latest run on <c>main</c>.</summary>
public sealed record PipelineReference(Uri CollectionUri, string Project, int DefinitionId) : AdoReference(CollectionUri, Project)
{
    public override string Key => $"{KeyPrefix}/pipeline/{DefinitionId}";

    /// <summary>The pipeline's runs page in the Azure DevOps web UI.</summary>
    public Uri WebUri => new(ProjectUri, $"_build?definitionId={DefinitionId}");
}
