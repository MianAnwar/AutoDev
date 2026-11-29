using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Model;
using AutoDev.Data;
using AutoDev.Data.Artifacts;
using AutoDev.Sandbox.Controller;
using AutoDev.Sandbox.Controller.Attempts;
using AutoDev.Sandbox.Controller.Client;
using AutoDev.Sandbox.Controller.Lifecycle;
using AutoDev.Sandbox.Controller.Provisioning;
using AutoDev.Sandbox.Controller.Repos;
using AutoDev.Sandbox.Tests.Support;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AutoDev.Sandbox.Tests.Controller;

/// <summary>
/// The controller's internal attempt API, <c>POST /internal/sandboxes/reacquire</c> (spec Sections 3.2 Z4 and 5.4 Resume):
/// only the agent-runner may call it, refusals are 409 with their code, malformed requests are 400, and preparation
/// failures carry their error type.
/// </summary>
public sealed class AttemptApiTests : IDisposable
{
    private const string RunId = "ar_01JC4V2D8F0H2K4M6P8R0T2V4X";
    private const string Case = "AD-2026-004211";
    private const string AgentRunner = "spiffe://autodev.local/ns/autodev/sa/autodev-agent-runner-implement";
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;
    private static readonly RepoPin Pin = new(new RepoId("ssi", "sample-service"), "main", new string('a', 40), Now);
    private readonly ArtifactScope _scope = new("ssi-core", Case, Now, "40-implement", "a1");
    private readonly FakeSandboxProvisioner _provisioner = new();
    private readonly TempDirectory _temp = new();
    private readonly IOptions<SandboxOptions> _options;

    public AttemptApiTests() => _options = Options.Create(new SandboxOptions
    {
        RunTokenKey = Convert.ToBase64String(new byte[32]),
        BundleCacheRoot = _temp.Sub("cache"),
        AgentRunnerIdentities = [AgentRunner],
    });

    public void Dispose() => _temp.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ARetriedAttemptGetsTheReadyPodOfItsAttemptAndOlderPodsAreDeleted()
    {
        Seed("sbx-00000000000a", attempt: 1);
        Seed("sbx-00000000000b", attempt: 2);
        await using AttemptApiHost api = await StartAsync(production: false);
        SandboxReacquireRequest request = Reacquire(Lease("sbx-00000000000a", 1), 2);

        for (int send = 1; send <= 2; send++)
        {
            using HttpResponseMessage response = await api.ReacquireAsync(request, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            SandboxLease lease = (await response.Content.ReadFromJsonAsync<SandboxReacquireResponse>(Ct))!.Lease;
            Assert.Equal(("sbx-00000000000b", 2, RunId, SandboxMode.Writable), (lease.SandboxId, lease.Attempt, lease.RunId, lease.Mode));
        }
        Assert.Equal(["sbx-00000000000b"], (await _provisioner.ListAsync(SandboxQuery.All, Ct)).Select(s => s.SandboxId));
    }

    [Fact]
    public async Task RefusalsAre409WithTheirCodeAndTouchNoPod()
    {
        Seed("sbx-00000000000a", attempt: 1);
        Seed("sbx-00000000000b", attempt: 4);
        await using AttemptApiHost api = await StartAsync(production: false);

        await AssertRefused(api, Reacquire(Lease("sbx-00000000000a", 1), 1), SandboxAttemptApi.StaleAttempt);
        await AssertRefused(api, Reacquire(Lease("sbx-00000000000a", 1), 2) with { AgentRunId = "ar_01JC4V2D8F0H2K4M6P8R0T2V4Y" }, SandboxAttemptApi.RunMismatch);
        // The controller's own binding: the run already holds a pod of attempt 4.
        await AssertRefused(api, Reacquire(Lease("sbx-00000000000a", 1), 3), SandboxAttemptApi.StaleAttempt);
        // The run's pods are Writable, so a lease claiming another mode does not match them.
        await AssertRefused(api, Reacquire(Lease("sbx-00000000000a", 1) with { Mode = SandboxMode.ReadOnly }, 5), SandboxAttemptApi.RunMismatch);
        await AssertRefused(api, Reacquire(Lease("sbx-00000000000a", 1), 5) with { Scope = _scope with { CaseId = "AD-2026-009999" } }, SandboxAttemptApi.RunMismatch);

        Assert.Equal(2, (await _provisioner.ListAsync(SandboxQuery.All, Ct)).Count);
    }

    [Fact]
    public async Task MalformedRequestsAre400()
    {
        await using AttemptApiHost api = await StartAsync(production: false);
        SandboxReacquireRequest valid = Reacquire(Lease("sbx-00000000000a", 1), 2);
        string validJson = JsonSerializer.Serialize(valid, JsonSerializerOptions.Web);

        string[] bodies =
        [
            "{",
            "{}",
            validJson.Replace("\"pin\":", "\"ignored\":", StringComparison.Ordinal),
            validJson.Replace("\"writableScope\":[]", "\"writableScope\":null", StringComparison.Ordinal),
            validJson.Replace("\"writableScope\":[]", "\"writableScope\":[\"src/**\",null]", StringComparison.Ordinal),
            validJson.Replace($"\"agentRunId\":\"{RunId}\"", "\"agentRunId\":null", StringComparison.Ordinal),
            validJson.Replace("\"owner\":\"ssi\"", "\"owner\":null", StringComparison.Ordinal),
            validJson.Replace("\"pin\":{", "\"pin\":null,\"ignored\":{", StringComparison.Ordinal),
            Json(valid with { AgentRunId = "ar 1" }),
            Json(valid with { Scope = _scope with { CaseId = "../AD-2026-004211" } }),
            Json(valid with { Scope = _scope with { Tenant = "ssi-core/bad" } }),
            Json(valid with { Pin = Pin with { BaseSha = "main" } }),
            Json(valid with { Pin = Pin with { Repo = new RepoId("ssi", "..") } }),
            Json(valid with { PreviousLease = valid.PreviousLease with { Mode = (SandboxMode)42 } }),
            Json(valid with { NewAttempt = 0, PreviousLease = valid.PreviousLease with { Attempt = -1 } }),
        ];
        foreach ((string body, int index) in bodies.Select((b, i) => (b, i)))
        {
            Assert.NotEqual(validJson, body);
            using HttpResponseMessage response = await api.PostRawAsync(body, Ct);
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"body {index}: {response.StatusCode}");
            Assert.Equal("""{"errorType":"BadRequest","nonRetryable":true}""", await response.Content.ReadAsStringAsync(Ct));
        }
        Assert.Empty(await _provisioner.ListAsync(SandboxQuery.All, Ct));
    }

    [Fact]
    public async Task OversizedBodiesAre413()
    {
        await using AttemptApiHost api = await StartAsync(production: false);
        string body = Json(Reacquire(Lease("sbx-00000000000a", 1), 2)).Replace("\"writableScope\":[]",
            "\"writableScope\":[" + string.Join(',', Enumerable.Range(0, 5000).Select(i => $"\"src/{i:D6}/**\"")) + "]", StringComparison.Ordinal);
        Assert.True(body.Length > SandboxAttemptEndpoints.MaxRequestBytes);

        using HttpResponseMessage response = await api.PostRawAsync(body, Ct);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task PreparationFailuresCarryTheirErrorType()
    {
        await using AttemptApiHost api = await StartAsync(production: false);
        // No pod is left to reuse, so the controller rebuilds one; an invalid writable scope fails that before any pod exists.
        SandboxReacquireRequest request = Reacquire(Lease("sbx-00000000000a", 1), 2) with { WritableScope = ["../outside/**"] };

        using HttpResponseMessage response = await api.ReacquireAsync(request, Ct);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("""{"errorType":"BadRequest","nonRetryable":true}""", await response.Content.ReadAsStringAsync(Ct));
        Assert.Empty(await _provisioner.ListAsync(SandboxQuery.All, Ct));
    }

    [Fact]
    public async Task ProductionRefusesACallerWithoutTheAgentRunnerCertificate()
    {
        Seed("sbx-00000000000a", attempt: 1);
        using X509Certificate2 ca = Certificates.CreateCa("autodev-runner-ca");
        _options.Value.RunnerCaPath = WritePem(ca);
        await using AttemptApiHost api = await StartAsync(production: true);

        using HttpResponseMessage response = await api.ReacquireAsync(Reacquire(Lease("sbx-00000000000a", 1), 2), Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Single(await _provisioner.ListAsync(SandboxQuery.All, Ct));
    }

    [Fact]
    public void ProductionNeedsTheAgentRunnerIdentitiesAndTheirCa()
    {
        var withoutCa = new AttemptApiAuthorizer(_options, production: true);
        Assert.Throws<InvalidOperationException>(withoutCa.EnsureConfigured);

        _options.Value.RunnerCaPath = Path.Join(_temp.Path, "ca.pem");
        _options.Value.AgentRunnerIdentities.Clear();
        Assert.Throws<InvalidOperationException>(new AttemptApiAuthorizer(_options, production: true).EnsureConfigured);

        new AttemptApiAuthorizer(_options, production: false).EnsureConfigured();
    }

    [Fact]
    public async Task LocalModeAdmitsOnlyLoopbackCallers()
    {
        var authorizer = new AttemptApiAuthorizer(_options, production: false);

        Assert.True(await authorizer.IsAgentRunnerAsync(Caller(IPAddress.Loopback), Ct));
        Assert.True(await authorizer.IsAgentRunnerAsync(Caller(IPAddress.IPv6Loopback), Ct));
        Assert.False(await authorizer.IsAgentRunnerAsync(Caller(IPAddress.Parse("10.244.1.17")), Ct));
        Assert.False(await authorizer.IsAgentRunnerAsync(Caller(null), Ct));
    }

    [Fact]
    public async Task ProductionAdmitsOnlyAnAgentRunnerCertificateFromItsCa()
    {
        using X509Certificate2 ca = Certificates.CreateCa("autodev-runner-ca");
        using X509Certificate2 otherCa = Certificates.CreateCa("someone-else");
        _options.Value.RunnerCaPath = WritePem(ca);
        var authorizer = new AttemptApiAuthorizer(_options, production: true);
        authorizer.EnsureConfigured();

        using X509Certificate2 runner = Certificates.CreateLeaf(ca, AgentRunner, Certificates.ClientAuth);
        using X509Certificate2 verifyRunner = Certificates.CreateLeaf(ca, "spiffe://autodev.local/ns/autodev/sa/autodev-verify-runner", Certificates.ClientAuth);
        using X509Certificate2 forged = Certificates.CreateLeaf(otherCa, AgentRunner, Certificates.ClientAuth);
        using X509Certificate2 serverOnly = Certificates.CreateLeaf(ca, AgentRunner, Certificates.ServerAuth);

        Assert.True(await authorizer.IsAgentRunnerAsync(Caller(IPAddress.Parse("10.244.1.17"), runner), Ct));
        Assert.False(await authorizer.IsAgentRunnerAsync(Caller(IPAddress.Parse("10.244.1.17"), verifyRunner), Ct));
        Assert.False(await authorizer.IsAgentRunnerAsync(Caller(IPAddress.Parse("10.244.1.17"), forged), Ct));
        Assert.False(await authorizer.IsAgentRunnerAsync(Caller(IPAddress.Parse("10.244.1.17"), serverOnly), Ct));
        // Loopback is no exception in Production.
        Assert.False(await authorizer.IsAgentRunnerAsync(Caller(IPAddress.Loopback), Ct));
    }

    [Fact]
    public void UriSansListOnlyTheUriEntries()
    {
        using X509Certificate2 ca = Certificates.CreateCa("autodev-runner-ca");
        using X509Certificate2 leaf = Certificates.CreateLeaf(ca, AgentRunner, Certificates.ClientAuth, extraUri: "spiffe://autodev.local/ns/autodev/sa/other");

        Assert.Equal([AgentRunner, "spiffe://autodev.local/ns/autodev/sa/other"], AttemptApiAuthorizer.UriSans(leaf));
        Assert.Empty(AttemptApiAuthorizer.UriSans(ca));
    }

    private async Task AssertRefused(AttemptApiHost api, SandboxReacquireRequest request, string code)
    {
        using HttpResponseMessage response = await api.ReacquireAsync(request, Ct);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal($$"""{"code":"{{code}}"}""", await response.Content.ReadAsStringAsync(Ct));
    }

    private Task<AttemptApiHost> StartAsync(bool production) =>
        AttemptApiHost.StartAsync(Lifecycle(), new AttemptApiAuthorizer(_options, production), Ct);

    private SandboxLifecycle Lifecycle()
    {
        var store = new ArtifactStore(new InMemoryBlobBackend(), new InMemoryArtifactIndex(), Options.Create(new ArtifactStoreOptions()));
        var git = new GitProcess(_options);
        var fetcher = new GitRepoFetcher(git, new LocalRepoRemote(_options), new BundleCache(_options), _options, TimeProvider.System);
        var connector = new SandboxdConnector(_options, new ConfigurationRunTokenKeyProvider(_options), allowPlainHttp: true);
        return new SandboxLifecycle(_provisioner, fetcher, connector, store, SamplePolicy.Source, _options, TimeProvider.System, NullLogger<SandboxLifecycle>.Instance);
    }

    private SandboxReacquireRequest Reacquire(SandboxLease previous, int attempt) => new(_scope, RunId, previous, attempt, Pin);

    private static SandboxLease Lease(string id, int attempt) => new(id, $"fake://{id}", SandboxMode.Writable, RunId, attempt, Now.AddHours(1), "fake");

    private void Seed(string id, int attempt) =>
        _provisioner.Seed(new ProvisionedSandbox(id, $"fake://{id}", "fake", "ssi-core", Case, RunId, attempt, SandboxMode.Writable, Now.AddHours(1), Ready: true));

    private string WritePem(X509Certificate2 certificate)
    {
        string path = Path.Join(_temp.Path, $"ca-{Guid.NewGuid():N}.pem");
        File.WriteAllText(path, certificate.ExportCertificatePem());
        return path;
    }

    private static string Json(SandboxReacquireRequest request) => JsonSerializer.Serialize(request, JsonSerializerOptions.Web);

    private static DefaultHttpContext Caller(IPAddress? address, X509Certificate2? certificate = null)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = address;
        context.Connection.ClientCertificate = certificate;
        return context;
    }
}
