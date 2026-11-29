using System.Net;
using System.Text;
using System.Text.Json;

namespace AutoDev.Agents.Tests.Support;

/// <summary>A stub HTTP handler that replays recorded Claude API responses (spec Section 11.6) and records requests.</summary>
internal sealed class RecordedResponses : HttpMessageHandler
{
    private readonly Queue<Func<HttpResponseMessage>> _responses = new();

    public List<HttpRequestMessage> Requests { get; } = [];

    public List<string> Bodies { get; } = [];

    /// <summary>Queues the fixture file <paramref name="name"/>.</summary>
    public RecordedResponses Then(string name)
    {
        string text = File.ReadAllText(TestPaths.Fixture(name));
        _responses.Enqueue(() => FromFixture(text));
        return this;
    }

    /// <summary>Queues a network failure.</summary>
    public RecordedResponses ThenNetworkError()
    {
        _responses.Enqueue(() => throw new HttpRequestException("connection reset"));
        return this;
    }

    /// <summary>Queues a raw response.</summary>
    public RecordedResponses Then(HttpStatusCode status, string body, params (string Name, string Value)[] headers)
    {
        _responses.Enqueue(() =>
        {
            var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            foreach (var (name, value) in headers) response.Headers.TryAddWithoutValidation(name, value);
            return response;
        });
        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken));
        if (_responses.Count == 0) throw new InvalidOperationException("No recorded response left");
        return _responses.Dequeue()();
    }

    private static HttpResponseMessage FromFixture(string text)
    {
        using JsonDocument fixture = JsonDocument.Parse(text);
        JsonElement root = fixture.RootElement;
        var response = new HttpResponseMessage((HttpStatusCode)root.GetProperty("status").GetInt32())
        {
            Content = new StringContent(root.GetProperty("body").GetRawText(), Encoding.UTF8, "application/json"),
        };
        foreach (JsonProperty header in root.GetProperty("headers").EnumerateObject())
            response.Headers.TryAddWithoutValidation(header.Name, header.Value.GetString());
        return response;
    }
}
