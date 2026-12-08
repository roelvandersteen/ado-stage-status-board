namespace AdoStageStatusBoard.Core.Models;

/// <summary>The environments a release is deployed to, in deployment order.</summary>
public enum DeploymentEnvironment
{
    Dev,
    Stg,
    Beta,
    Lt,
    Prd
}
