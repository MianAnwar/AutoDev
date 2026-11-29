using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using AutoDev.Contracts.Model;
using AutoDev.Data.Artifacts;
using AutoDev.Data.Inbox;
using AutoDev.Edge.Security.Inbox;
using AutoDev.Edge.Security.Signer;
using AutoDev.Edge.Security.Verification;
using AutoDev.Edge.Tests.TestSupport;
using AutoDev.Ingress;
using AutoDev.Ingress.Slack;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace AutoDev.Edge.Tests.Ingress;

/// <summary>
/// Ingress over real HTTP (Kestrel on a loopback port; Microsoft.AspNetCore.Mvc.Testing is not pinned): signatures, size
/// limits, rate limits, idempotency and the metadata-only inbox row (spec Sections 3.1, 3.3, 9.4 and 10.4).
/// </summary>
public sealed class IngressHttpTests : IAsyncLifetime
{
    private const string GitHubSecret = "gh-test-secret-not-real";
    private readonly FakeSigner _signer = new();
    private WebApplication _app = null!;
    private HttpClient _http = null!;

    public async ValueTask InitializeAsync()
    {
        _app = IngressApp.Build(Args("Local"), builder => builder.Services.AddSingleton<IApprovalSignerClient>(_signer));
        await _app.StartAsync();
        string address = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        _http = new HttpClient { BaseAddress = new Uri(address) };
    }

    public async ValueTask DisposeAsync()
    {
        _http.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
    }

    private IInboxStore Inbox => _app.Services.GetRequiredService<IInboxStore>();

    [Fact]
    public async Task Answers_the_url_verification_challenge()
    {
        byte[] body = Encoding.UTF8.GetBytes("""{"type":"url_verification","challenge":"chal-123","token":"x"}""");
        using HttpResponseMessage response = await PostSlackAsync("/slack/events", body, DateTimeOffset.UtcNow);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("chal-123", JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).RootElement.GetProperty("challenge").GetString());
    }

    [Fact]
    public async Task Persists_a_mention_once_across_slack_retries_with_metadata_only_routing()
    {
        byte[] body = TestSlack.Mention("Ev0001", "<@U0BOT> reopen please, patient MRN 12345", threadTs: "1793715525.001200");
        using HttpResponseMessage first = await PostSlackAsync("/slack/events", body, DateTimeOffset.UtcNow);
        using HttpResponseMessage retry = await PostSlackAsync("/slack/events", body, DateTimeOffset.UtcNow, retry: true);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        IReadOnlyList<InboxEntry> pending = await Inbox.ClaimPendingAsync(10, TimeSpan.FromMinutes(1), DateTimeOffset.UtcNow, TestContext.Current.CancellationToken);
        InboxEntry entry = Assert.Single(pending);
        Assert.Equal("slack:T0TEST:Ev0001", entry.Row.Key);
        Assert.DoesNotContain("MRN", entry.Row.RoutingJson, StringComparison.Ordinal);
        Assert.DoesNotContain("please", entry.Row.RoutingJson, StringComparison.Ordinal);

        InboxRouting routing = InboxRouting.FromJson(entry.Row.RoutingJson);
        Assert.Equal(InboxRoutingKinds.ChatMessage, routing.Kind);
        Assert.Equal(ChatCommands.Reopen, routing.Command);
        Assert.Equal("1793715525.001200", routing.Thread);

        string prefix = "autodev-artifacts-ssi-core/restricted/";
        Assert.StartsWith(prefix, entry.Row.BlobRef, StringComparison.Ordinal);
        byte[]? stored = await _app.Services.GetRequiredService<IBlobBackend>()
            .ReadAsync(new BlobLocation("ssi-core", "restricted", entry.Row.BlobRef[prefix.Length..]), TestContext.Current.CancellationToken);
        Assert.Equal(body, stored);
    }

    [Fact]
    public async Task Rejects_a_bad_or_stale_signature_without_persisting()
    {
        byte[] body = TestSlack.Mention("Ev0002", "<@U0BOT> hello");
        using HttpResponseMessage forged = await PostSlackAsync("/slack/events", body, DateTimeOffset.UtcNow, secret: "wrong-secret");
        using HttpResponseMessage stale = await PostSlackAsync("/slack/events", body, DateTimeOffset.UtcNow.AddMinutes(-6));

        Assert.Equal(HttpStatusCode.Unauthorized, forged.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, stale.StatusCode);
        Assert.Null(await Inbox.GetAsync("slack:T0TEST:Ev0002", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Rejects_an_oversized_body_with_413()
    {
        byte[] body = TestSlack.Mention("Ev0003", "<@U0BOT> " + new string('x', 5000));
        using HttpResponseMessage response = await PostSlackAsync("/slack/events", body, DateTimeOffset.UtcNow);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task Drops_events_from_autodev_bots()
    {
        using HttpResponseMessage response = await PostSlackAsync("/slack/events", TestSlack.Mention("Ev0004", "<@U0BOT> hi", botId: "B0AUTODEV"),
            DateTimeOffset.UtcNow);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(await Inbox.GetAsync("slack:T0TEST:Ev0004", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Forwards_a_gate_click_to_the_signer_and_persists_the_token_in_its_own_column()
    {
        byte[] body = TestSlack.BlockAction(TestSlack.Card);
        DateTimeOffset sent = DateTimeOffset.UtcNow;
        using HttpResponseMessage response = await PostSlackAsync("/slack/interactivity", body, sent, form: true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        ChatMintRequest forwarded = Assert.Single(_signer.Requests);
        Assert.Equal(body, Convert.FromBase64String(forwarded.RawBodyBase64));
        InboxEntry entry = Assert.Single(await Inbox.ClaimPendingAsync(10, TimeSpan.FromMinutes(1), DateTimeOffset.UtcNow, TestContext.Current.CancellationToken));
        Assert.StartsWith("slack-int:T0TEST:1793715525.001200:autodev.gate.approve:", entry.Row.Key, StringComparison.Ordinal);
        InboxRouting routing = InboxRouting.FromJson(entry.Row.RoutingJson);
        Assert.Equal(InboxRoutingKinds.GateDecision, routing.Kind);
        Assert.Equal(TestSlack.Card.GateId, routing.Card!.GateId);
        Assert.DoesNotContain(FakeSigner.Token, entry.Row.RoutingJson, StringComparison.Ordinal);
        Assert.Equal(FakeSigner.Token, entry.Row.ActorToken!.Token);
        // The signer's expiry is kept, but never more than 5 minutes after the row was written.
        Assert.InRange(entry.Row.ActorToken.ExpiresAt, sent, entry.Row.ReceivedAt + TimeSpan.FromMinutes(5));
    }

    [Fact]
    public async Task Request_changes_opens_the_comment_modal_instead_of_deciding()
    {
        byte[] body = TestSlack.BlockAction(TestSlack.Card with { Decision = DecisionKind.RequestChanges });
        using HttpResponseMessage response = await PostSlackAsync("/slack/interactivity", body, DateTimeOffset.UtcNow, form: true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(_signer.Requests);
        Assert.Single(((LocalModalOpener)_app.Services.GetRequiredService<ISlackModalOpener>()).Opened);
        Assert.Empty(await Inbox.ClaimPendingAsync(10, TimeSpan.FromMinutes(1), DateTimeOffset.UtcNow, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Github_deliveries_are_idempotent_by_delivery_id_and_only_autodev_prs_are_kept()
    {
        byte[] autodev = PullRequestOpened("autodev/AD-2026-000007/v1");
        using HttpResponseMessage first = await PostGitHubAsync(autodev, "d-0001");
        using HttpResponseMessage redelivery = await PostGitHubAsync(autodev, "d-0001");
        using HttpResponseMessage human = await PostGitHubAsync(PullRequestOpened("feature/manual"), "d-0002");
        using HttpResponseMessage forged = await PostGitHubAsync(autodev, "d-0003", secret: "other");

        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, redelivery.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, human.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, forged.StatusCode);
        InboxEntry entry = Assert.Single(await Inbox.ClaimPendingAsync(10, TimeSpan.FromMinutes(1), DateTimeOffset.UtcNow, TestContext.Current.CancellationToken));
        Assert.Equal("gh:d-0001", entry.Row.Key);
        Assert.True(entry.Row.ExpiresAt - entry.Row.ReceivedAt >= TimeSpan.FromDays(45));
        Assert.Equal("autodev/AD-2026-000007/v1", InboxRouting.FromJson(entry.Row.RoutingJson).HeadRef);
    }

    [Fact]
    public async Task The_dev_endpoint_injects_a_message_and_is_rate_limited()
    {
        var statuses = new List<HttpStatusCode>();
        for (int i = 0; i < 3; i++)
        {
            using HttpResponseMessage response = await _http.PostAsync("/dev/messages",
                new StringContent($$"""{"text":"<@U0BOT> new bug {{i}}","eventId":"EvDev{{i}}"}""", Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);
            statuses.Add(response.StatusCode);
        }
        Assert.Equal([HttpStatusCode.Accepted, HttpStatusCode.Accepted, HttpStatusCode.TooManyRequests], statuses);
        Assert.NotNull(await Inbox.GetAsync("slack:TLOCAL:EvDev0", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task The_dev_endpoint_does_not_exist_in_production()
    {
        await using WebApplication production = IngressApp.Build(Args("Production"));
        IEnumerable<string?> routes = ((IEndpointRouteBuilder)production).DataSources
            .SelectMany(d => d.Endpoints).OfType<RouteEndpoint>().Select(e => e.RoutePattern.RawText);
        Assert.Contains("/slack/events", routes);
        Assert.DoesNotContain("/dev/messages", routes);
    }

    private Task<HttpResponseMessage> PostSlackAsync(string path, byte[] body, DateTimeOffset at, string secret = TestSlack.SigningSecret,
        bool retry = false, bool form = false)
    {
        var content = new ByteArrayContent(body);
        content.Headers.ContentType = new MediaTypeHeaderValue(form ? "application/x-www-form-urlencoded" : "application/json");
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = content };
        foreach ((string name, string value) in TestSlack.Headers(body, at, secret)) request.Headers.Add(name, value);
        if (retry) request.Headers.Add(SlackRequestSignature.RetryNumHeader, "1");
        return _http.SendAsync(request);
    }

    private Task<HttpResponseMessage> PostGitHubAsync(byte[] body, string delivery, string secret = GitHubSecret)
    {
        var content = new ByteArrayContent(body);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        var request = new HttpRequestMessage(HttpMethod.Post, "/github/webhooks") { Content = content };
        request.Headers.Add(GitHubWebhookSignature.SignatureHeader, GitHubWebhookSignature.Compute(Encoding.UTF8.GetBytes(secret), body));
        request.Headers.Add(GitHubWebhookSignature.DeliveryHeader, delivery);
        request.Headers.Add(GitHubWebhookSignature.EventHeader, "pull_request");
        return _http.SendAsync(request);
    }

    private static byte[] PullRequestOpened(string headRef) => JsonSerializer.SerializeToUtf8Bytes(new
    {
        action = "opened",
        repository = new { full_name = "ssi/timekeeping-api" },
        sender = new { login = "autodev-writer[bot]" },
        pull_request = new { number = 17, merged = false, head = new { @ref = headRef, sha = new string('b', 40) } },
    });

    private static string[] Args(string mode) =>
    [
        "--urls=http://127.0.0.1:0",
        $"--AutoDev:Mode={mode}",
        "--AutoDev:Ingress:Tenant=ssi-core",
        $"--AutoDev:Ingress:GitHubWebhookSecret={GitHubSecret}",
        "--AutoDev:Ingress:SlackMaxBytes=4096",
        "--AutoDev:Ingress:DevPermitsPerSecond=1",
        $"--AutoDev:Slack:SigningSecret={TestSlack.SigningSecret}",
        $"--AutoDev:Slack:AllowedAppIds:0={TestSlack.AppId}",
        $"--AutoDev:Slack:AllowedTeamIds:0={TestSlack.TeamId}",
        "--AutoDev:Slack:OwnBotIds:0=B0AUTODEV",
        "--AutoDev:ApprovalSigner:Client:BaseUrl=http://127.0.0.1:9/",
    ];

    /// <summary>Stands in for <c>autodev-approval-signer</c>; the signer itself is tested in ActorTokenMinterTests.</summary>
    private sealed class FakeSigner : IApprovalSignerClient
    {
        public const string Token = "header.payload.signature";

        public List<ChatMintRequest> Requests { get; } = [];

        public Task<MintResponse> MintForChatAsync(ChatMintRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Task.FromResult(new MintResponse(Token, null, DateTimeOffset.UtcNow.AddHours(1)));
        }

        public Task<MintResponse> MintForPortalAsync(PortalMintRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<AutoDev.Contracts.Security.TrustedKeys> GetActorKeysAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
