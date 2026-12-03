namespace AdoStageStatusBoard.Web.Ado;

/// <summary>Supplies a bearer token for Azure DevOps on behalf of a signed-in user.</summary>
public interface IAdoAccessTokenProvider
{
    Task<string> GetAccessTokenAsync(AdoCaller caller, CancellationToken cancellationToken);
}
