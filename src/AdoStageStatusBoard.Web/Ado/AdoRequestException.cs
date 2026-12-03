using System.Net;

namespace AdoStageStatusBoard.Web.Ado;

/// <summary>An Azure DevOps call failed. <see cref="Exception.Message" /> is safe to show to the user.</summary>
public sealed class AdoRequestException(string message, HttpStatusCode? statusCode, Exception? innerException = null)
    : Exception(message, innerException)
{
    public HttpStatusCode? StatusCode { get; } = statusCode;
}
