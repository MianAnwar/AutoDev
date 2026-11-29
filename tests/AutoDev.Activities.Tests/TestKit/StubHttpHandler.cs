using System.Net;
using System.Text;

namespace AutoDev.Activities.Tests.TestKit;

/// <summary>One recorded request: method, full URI and body.</summary>
internal sealed record RecordedRequest(HttpMethod Method, Uri Uri, string Body);

/// <summary>
/// A scripted HTTP handler: routes are matched in order by method and a path fragment, each answering with a recorded
/// fixture. Every request is recorded so tests can assert what was (and was not) sent.
/// </summary>
internal sealed class StubHttpHandler : HttpMessageHandler
{
    private readonly List<(HttpMethod Method, string PathPart, Func<RecordedRequest, HttpResponseMessage> Respond)> _routes = [];

    public List<RecordedRequest> Requests { get; } = [];

    public StubHttpHandler On(HttpMethod method, string pathPart, HttpStatusCode status, string body = "{}", string contentType = "application/json") =>
        On(method, pathPart, _ => Response(status, body, contentType));

    public StubHttpHandler On(HttpMethod method, string pathPart, Func<RecordedRequest, HttpResponseMessage> respond)
    {
        _routes.Add((method, pathPart, respond));
        return this;
    }

    public static HttpResponseMessage Response(HttpStatusCode status, string body = "{}", string contentType = "application/json") =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, contentType) };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        var recorded = new RecordedRequest(request.Method, request.RequestUri!, body);
        Requests.Add(recorded);
        foreach (var route in _routes)
        {
            if (route.Method == request.Method && request.RequestUri!.PathAndQuery.Contains(route.PathPart, StringComparison.Ordinal)) return route.Respond(recorded);
        }
        return Response(HttpStatusCode.NotFound, "{\"message\":\"Not Found\"}");
    }
}
