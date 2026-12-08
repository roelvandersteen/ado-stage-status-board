using System.Net;

namespace AdoStageStatusBoard.Web.Ado;

/// <summary>An Azure DevOps call failed. <see cref="Exception.Message" /> is safe to show to the user.</summary>
public sealed class AdoRequestException(string message, HttpStatusCode? statusCode, Exception? innerException = null)
    : Exception(message, innerException)
{
    /// <summary>Set when the failure affects every call, not just this run; see <see cref="AdoConnectionMonitor" />.</summary>
    public AdoConnectionProblem? ConnectionProblem { get; init; }

    public HttpStatusCode? StatusCode { get; } = statusCode;
}
