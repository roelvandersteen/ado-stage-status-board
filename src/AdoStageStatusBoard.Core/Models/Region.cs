using System.Diagnostics.CodeAnalysis;

namespace AdoStageStatusBoard.Core.Models;

/// <summary>Deployment regions. <see cref="WE" /> is the default when a stage name carries no region.</summary>
[SuppressMessage("ReSharper", "InconsistentNaming")]
public enum Region
{
    WE,
    CUS,
    CN3
}
