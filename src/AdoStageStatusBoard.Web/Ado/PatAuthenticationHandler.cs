using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Options;

namespace AdoStageStatusBoard.Web.Ado;

/// <summary>Adds the personal access token to every Azure DevOps request, as Basic authentication with an empty user name.</summary>
internal sealed class PatAuthenticationHandler(IOptions<AzureDevOpsOptions> options) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($":{options.Value.Pat}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);
        return base.SendAsync(request, cancellationToken);
    }
}
