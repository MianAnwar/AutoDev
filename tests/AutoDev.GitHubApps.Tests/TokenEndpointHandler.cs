using System.Net;
using System.Text;

namespace AutoDev.GitHubApps.Tests;

/// <summary>
/// Stands in for GitHub's <c>POST /app/installations/{id}/access_tokens</c>: records each request and answers with a fresh,
/// clearly fake token that expires one hour after the current time of <paramref name="time"/>.
/// </summary>
internal sealed class TokenEndpointHandler(TimeProvider time) : HttpMessageHandler
{
    public List<(HttpMethod Method, string Path, string? AuthScheme, string Body)> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add((request.Method, request.RequestUri!.AbsolutePath, request.Headers.Authorization?.Scheme, body));
        string expires = time.GetUtcNow().AddHours(1).ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);
        string json = $$"""{"token":"fake-installation-token-{{Requests.Count}}","expires_at":"{{expires}}"}""";
        return new HttpResponseMessage(HttpStatusCode.Created) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }
}
