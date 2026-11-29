using System.Net;
using System.Net.Http.Json;
using System.Text;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using AutoDev.Data;
using AutoDev.Data.Artifacts;
using AutoDev.Sandbox.Controller;
using AutoDev.Sandbox.Controller.Activities;
using AutoDev.Sandbox.Controller.Attempts;
using AutoDev.Sandbox.Controller.Client;
using AutoDev.Sandbox.Controller.Lifecycle;
using AutoDev.Sandbox.Controller.Provisioning;
using AutoDev.Sandbox.Controller.Repos;
using AutoDev.Sandbox.Protocol;
using AutoDev.Sandbox.Tests.Support;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AutoDev.Sandbox.Tests.EndToEnd;

/// <summary>
/// A retried Implementer attempt in Local mode against the real <c>sandboxd</c> host in process (spec Sections 5.3 and 5.4
/// Resume): attempt 1 edits inside its bound writable scope and checkpoints its workspace patch as
/// <c>agent.workspace_patch</c>; attempt 2 calls the controller's attempt API over HTTP, which rebuilds the sandbox from
/// the base SHA plus that patch, binds it to attempt 2 and deletes attempt 1's pod; <c>ExtractChangeset</c> with the
/// workflow's original lease then reads the pod the run is bound to now.
/// </summary>
public sealed class RetriedAttemptEndToEndTests : IAsyncDisposable
{
    private const string RunId = "ar_01JC4V2D8F0H2K4M6P8R0T2V4X";
    private const string FixedCalculator = "namespace App;\n\npublic static class Calculator\n{\n    public static int Add(int a, int b) => checked(a + b);\n}\n";
    private const string OverflowTest = "public class OverflowTests\n{\n    [Fact]\n    public void Overflows() => Assert.Throws<System.OverflowException>(() => App.Calculator.Add(int.MaxValue, 1));\n}\n";
    private static readonly RepoId Repo = new("ssi", "sample-service");
    private static readonly byte[] Key = Enumerable.Range(7, 32).Select(i => (byte)i).ToArray();
    private static readonly IReadOnlyList<string> Scope = ["src/App/**", "tests/**"];
    private readonly TempDirectory _temp = new();
    private readonly GitRepoFixture _origin;
    private readonly IOptions<SandboxOptions> _options;
    private readonly LocalSandboxProvisioner _provisioner;
    private readonly SandboxLifecycle _lifecycle;
    private readonly SandboxActivities _activities;
    private readonly ArtifactStore _store = new(new InMemoryBlobBackend(), new InMemoryArtifactIndex(), Options.Create(new ArtifactStoreOptions()));
    private readonly ArtifactScope _scope = new("ssi-core", "AD-2026-004211", new DateTimeOffset(2026, 11, 28, 9, 0, 0, TimeSpan.Zero), "40-implement", "a1");

    public RetriedAttemptEndToEndTests()
    {
        _origin = GitRepoFixture.Create(Path.Join(_temp.Path, "origin"), GitRepoFixture.DefaultFiles);
        _options = Options.Create(new SandboxOptions
        {
            RunTokenKey = Convert.ToBase64String(Key),
            BundleCacheRoot = _temp.Sub("cache"),
            LocalRoot = _temp.Sub("sandboxes"),
            LocalRepos = { [Repo.FullName()] = _origin.Path },
        });
        _provisioner = new LocalSandboxProvisioner(new InProcessSandboxdLauncher(), _options);
        var git = new GitProcess(_options);
        var cache = new BundleCache(_options);
        var fetcher = new GitRepoFetcher(git, new LocalRepoRemote(_options), cache, _options, TimeProvider.System);
        var connector = new SandboxdConnector(_options, new ConfigurationRunTokenKeyProvider(_options), allowPlainHttp: true);
        _lifecycle = new SandboxLifecycle(_provisioner, fetcher, connector, _store, SamplePolicy.Source, _options, TimeProvider.System, NullLogger<SandboxLifecycle>.Instance);
        _activities = new SandboxActivities(_lifecycle, fetcher, git, cache, _store, new ArtifactWriter(_store, TimeProvider.System), TimeProvider.System);
    }

    public async ValueTask DisposeAsync()
    {
        await _provisioner.DisposeAsync();
        _temp.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ARetriedAttemptRebuildsItsSandboxFromTheWorkspacePatch()
    {
        RepoPin pin = await _activities.PinRepoAsync(new PinRepoRequest(_scope, Repo, "main"));
        SandboxLease first = await _activities.AcquireSandboxAsync(new SandboxRequest(_scope, RunId, 1, SandboxMode.Writable, pin) { WritableScope = Scope });

        // Attempt 1 edits inside the approved scope; the pod refuses anything else.
        ArtifactRef patchRef;
        using (Runner one = new(first, attempt: 1))
        {
            await one.Client.WriteFileAsync(new WriteFileRequest { Context = one.Context(), Path = "src/App/Calculator.cs", Content = FixedCalculator }, cancellationToken: Ct);
            await one.Client.WriteFileAsync(new WriteFileRequest { Context = one.Context(), Path = "tests/App.Tests/OverflowTests.cs", Content = OverflowTest }, cancellationToken: Ct);
            await AssertStatus(StatusCode.PermissionDenied, one.Client.WriteFileAsync(new WriteFileRequest { Context = one.Context(), Path = "README.md", Content = "x" }, cancellationToken: Ct).ResponseAsync);

            // The harness checkpoints the workspace patch as agent.workspace_patch; then the attempt dies.
            PatchReply patch = await one.Client.CaptureWorkspacePatchAsync(new CapturePatchRequest { Context = one.Context() }, cancellationToken: Ct);
            patchRef = (await _store.PutAsync(new ArtifactWrite(_scope, ArtifactTypes.AgentWorkspacePatch, new ManifestProducer("agent", "implementer", "1"),
                _scope.CaseOpenedAt, DataClass: DataClasses.InternalCode), patch.Patch.Memory, Ct)).Ref;
        }

        // Attempt 2 asks the controller's attempt API for a sandbox rebuilt from the base SHA plus the patch.
        await using AttemptApiHost api = await AttemptApiHost.StartAsync(_lifecycle, new AttemptApiAuthorizer(_options, production: false), Ct);
        SandboxReacquireRequest request = new(_scope, RunId, first, 2, pin, patchRef) { WritableScope = Scope };
        SandboxLease second = await ReacquireAsync(api, request);
        Assert.Equal((2, RunId, SandboxMode.Writable), (second.Attempt, second.RunId, second.Mode));
        Assert.NotEqual(first.SandboxId, second.SandboxId);
        Assert.Equal([second.SandboxId], (await _provisioner.ListAsync(SandboxQuery.All, Ct)).Select(s => s.SandboxId));

        using (Runner two = new(second, attempt: 2))
        {
            // The rebuilt pod holds attempt 1's work and binds the same scope.
            ReadFileReply calculator = await two.Client.ReadFileAsync(new ReadFileRequest { Context = two.Context(), Path = "src/App/Calculator.cs" }, cancellationToken: Ct);
            Assert.Contains("checked(a + b)", calculator.Content, StringComparison.Ordinal);
            await AssertStatus(StatusCode.PermissionDenied, two.Client.WriteFileAsync(new WriteFileRequest { Context = two.Context(), Path = "README.md", Content = "x" }, cancellationToken: Ct).ResponseAsync);
            // Attempt 1 can no longer reach the run's sandbox.
            await AssertStatus(StatusCode.FailedPrecondition, two.Client.ReadFileAsync(new ReadFileRequest { Context = two.Context(asAttempt: 1), Path = "README.md" }, cancellationToken: Ct).ResponseAsync);
        }

        // Re-sending the request is idempotent; an attempt that is not newer is refused.
        Assert.Equal(second.SandboxId, (await ReacquireAsync(api, request)).SandboxId);
        using (HttpResponseMessage stale = await api.ReacquireAsync(new SandboxReacquireRequest(_scope, RunId, second, 2, pin, patchRef) { WritableScope = Scope }, Ct))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            Assert.Equal($$"""{"code":"{{SandboxAttemptApi.StaleAttempt}}"}""", await stale.Content.ReadAsStringAsync(Ct));
        }

        // The workflow still holds attempt 1's lease; ExtractChangeset uses the pod the run is bound to now.
        ChangesetExtraction extraction = await _activities.ExtractChangesetAsync(new ChangesetExtractionRequest(_scope, first));
        Assert.Equal(2, extraction.FilesChanged);
        string diff = Encoding.UTF8.GetString(await _store.GetContentAsync(extraction.ChangesetRef, Ct));
        Assert.Contains("+++ b/src/App/Calculator.cs", diff, StringComparison.Ordinal);
        Assert.Contains("+++ b/tests/App.Tests/OverflowTests.cs", diff, StringComparison.Ordinal);

        await _activities.ReleaseSandboxAsync(new SandboxReleaseRequest(_scope.Tenant, _scope.CaseId));
        Assert.Empty(await _provisioner.ListAsync(SandboxQuery.All, Ct));
    }

    private static async Task<SandboxLease> ReacquireAsync(AttemptApiHost api, SandboxReacquireRequest request)
    {
        using HttpResponseMessage response = await api.ReacquireAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<SandboxReacquireResponse>(Ct))!.Lease;
    }

    private static async Task AssertStatus(StatusCode expected, Task call) =>
        Assert.Equal(expected, (await Assert.ThrowsAsync<RpcException>(() => call)).StatusCode);

    /// <summary>The agent-runner side of one attempt: a channel to the leased pod and the token it derives itself.</summary>
    private sealed class Runner(SandboxLease lease, int attempt) : IDisposable
    {
        private readonly GrpcChannel _channel = GrpcChannel.ForAddress(lease.Endpoint);

        public Sandboxd.SandboxdClient Client => new(_channel);

        /// <summary>The call context of this attempt, or of <paramref name="asAttempt"/> with that attempt's token.</summary>
        public CallContext Context(int? asAttempt = null)
        {
            int used = asAttempt ?? attempt;
            return new() { SandboxId = lease.SandboxId, AgentRunId = lease.RunId, Attempt = used, RunToken = SandboxRunTokens.Derive(Key, lease.SandboxId, lease.RunId, used) };
        }

        public void Dispose() => _channel.Dispose();
    }
}
