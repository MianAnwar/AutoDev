using System.Globalization;
using System.Net;
using System.Text;

namespace AutoDev.Sandbox.Tests.Support;

/// <summary>
/// Stands in for GitHub's <c>POST /app/installations/{id}/access_tokens</c> behind the egress proxy: records each request
/// and answers with a clearly fake token valid for one hour, or with the status and body a test sets.
/// </summary>
public sealed class GitHubTokenStub(TimeProvider time) : HttpMessageHandler
{
    /// <summary>The requests seen so far: method, path, authorization scheme and body.</summary>
    public List<(HttpMethod Method, string Path, string? AuthScheme, string Body)> Requests { get; } = [];

    /// <summary>When set, every request is answered with this status and JSON body instead of a token.</summary>
    public (HttpStatusCode Status, string Body)? Failure { get; set; }

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add((request.Method, request.RequestUri!.AbsolutePath, request.Headers.Authorization?.Scheme, body));
        if (Failure is { } failure)
            return new HttpResponseMessage(failure.Status) { Content = new StringContent(failure.Body, Encoding.UTF8, "application/json") };
        string expires = time.GetUtcNow().AddHours(1).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        string json = $$"""{"token":"fake-read-token-{{Requests.Count}}","expires_at":"{{expires}}"}""";
        return new HttpResponseMessage(HttpStatusCode.Created) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }
}
