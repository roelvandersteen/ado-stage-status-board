using AdoStageStatusBoard.Core.Models;

namespace AdoStageStatusBoard.Web.Ado;

/// <summary>Read-only Azure DevOps Build REST calls the board needs.</summary>
public interface IAdoClient
{
    /// <summary>The most recently queued run of a pipeline on <c>main</c>, or <see langword="null" /> when there is none.</summary>
    Task<RunInfo?> GetLatestMainRunAsync(PipelineReference pipeline, CancellationToken cancellationToken);

    Task<RunInfo> GetRunAsync(RunReference run, CancellationToken cancellationToken);

    /// <summary>All timeline records of a run; empty when the run has no timeline yet.</summary>
    Task<IReadOnlyList<TimelineRecord>> GetTimelineAsync(RunReference run, CancellationToken cancellationToken);
}
