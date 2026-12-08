using System.Net;
using System.Text;

namespace AdoStageStatusBoard.Tests.Web.Ado;

/// <summary>Answers every request with a canned response and remembers the requests it saw.</summary>
internal sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    public List<HttpRequestMessage> Requests { get; } = [];

    public static StubHttpMessageHandler Json(string json, HttpStatusCode statusCode = HttpStatusCode.OK)
    {
        return new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(statusCode) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Task.FromResult(respond(request));
    }
}
