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
/// The whole sandbox path in Local mode against the real <c>sandboxd</c> host in process: PinRepo, AcquireSandbox (bundle,
/// Bind, Materialize, Restore), tool calls from a runner holding only the derived token, ExtractChangeset and
/// ReleaseSandbox (spec Sections 3.1, 5.3 and 5.4).
/// </summary>
public sealed class LocalSandboxEndToEndTests : IAsyncDisposable
{
    private const string RunId = "ar_01JC4V2D8F0H2K4M6P8R0T2V4X";
    private static readonly RepoId Repo = new("ssi", "sample-service");
    private static readonly byte[] Key = Enumerable.Range(100, 32).Select(i => (byte)i).ToArray();
    private readonly TempDirectory _temp = new();
    private readonly GitRepoFixture _origin;
    private readonly LocalSandboxProvisioner _provisioner;
    private readonly SandboxActivities _activities;
    private readonly ArtifactStore _store = new(new InMemoryBlobBackend(), new InMemoryArtifactIndex(), Options.Create(new ArtifactStoreOptions()));
    private readonly ArtifactScope _scope = new("ssi-core", "AD-2026-004211", new DateTimeOffset(2026, 11, 27, 9, 0, 0, TimeSpan.Zero), "10-investigate", "a1");

    public LocalSandboxEndToEndTests()
    {
        _origin = GitRepoFixture.Create(Path.Join(_temp.Path, "origin"), GitRepoFixture.DefaultFiles);
        IOptions<SandboxOptions> options = Options.Create(new SandboxOptions
        {
            RunTokenKey = Convert.ToBase64String(Key),
            BundleCacheRoot = _temp.Sub("cache"),
            LocalRoot = _temp.Sub("sandboxes"),
            LocalRepos = { [Repo.FullName()] = _origin.Path },
        });
        _provisioner = new LocalSandboxProvisioner(new InProcessSandboxdLauncher(), options);
        var git = new GitProcess(options);
        var cache = new BundleCache(options);
        var fetcher = new GitRepoFetcher(git, new LocalRepoRemote(options), cache, options, TimeProvider.System);
        var connector = new SandboxdConnector(options, new ConfigurationRunTokenKeyProvider(options), allowPlainHttp: true);
        var lifecycle = new SandboxLifecycle(_provisioner, fetcher, connector, _store, SamplePolicy.Source, options, TimeProvider.System, NullLogger<SandboxLifecycle>.Instance);
        _activities = new SandboxActivities(lifecycle, fetcher, git, cache, _store, new ArtifactWriter(_store, TimeProvider.System), TimeProvider.System);
    }

    public async ValueTask DisposeAsync()
    {
        await _provisioner.DisposeAsync();
        _temp.Dispose();
    }

    [Fact]
    public async Task AcquireUseExtractAndRelease()
    {
        RepoPin pin = await _activities.PinRepoAsync(new PinRepoRequest(_scope, Repo, "main"));
        Assert.Equal(_origin.Sha, pin.BaseSha);
        Assert.Equal(ArtifactTypes.RepoPin, pin.PinRef!.Type);

        SandboxLease lease = await _activities.AcquireSandboxAsync(new SandboxRequest(_scope, RunId, 1, SandboxMode.TestsOverlay, pin));
        Assert.StartsWith("http://127.0.0.1:", lease.Endpoint, StringComparison.Ordinal);
        // A retried acquire for the same (run, attempt) returns the prepared pod.
        Assert.Equal(lease.SandboxId, (await _activities.AcquireSandboxAsync(new SandboxRequest(_scope, RunId, 1, SandboxMode.TestsOverlay, pin))).SandboxId);

        // The runner derives the token itself from the shared key; the lease never carries it.
        using GrpcChannel channel = GrpcChannel.ForAddress(lease.Endpoint);
        var client = new Sandboxd.SandboxdClient(channel);
        string token = SandboxRunTokens.Derive(Key, lease.SandboxId, RunId, 1);
        CallContext Context(int attempt = 1, string? runToken = null) => new() { SandboxId = lease.SandboxId, AgentRunId = RunId, Attempt = attempt, RunToken = runToken ?? token };

        ReadFileReply readme = await client.ReadFileAsync(new ReadFileRequest { Context = Context(), Path = "README.md" }, cancellationToken: Ct);
        Assert.Equal("# Sample", readme.Content);

        StatusReply status = await client.StatusAsync(new StatusRequest { Context = Context() }, cancellationToken: Ct);
        Assert.Equal(_origin.Sha, status.HeadSha);
        Assert.Equal(WorkspaceMode.TestsOverlay, status.Mode);

        await client.WriteFileAsync(new WriteFileRequest { Context = Context(), Path = "tests/App.Tests/ReproTests.cs", Content = "public class ReproTests { }\n" }, cancellationToken: Ct);

        await AssertStatus(StatusCode.PermissionDenied, client.WriteFileAsync(new WriteFileRequest { Context = Context(), Path = "src/App/Evil.cs", Content = "x" }, cancellationToken: Ct).ResponseAsync);
        await AssertStatus(StatusCode.PermissionDenied, client.ReadFileAsync(new ReadFileRequest { Context = Context(), Path = "../origin/README.md" }, cancellationToken: Ct).ResponseAsync);
        await AssertStatus(StatusCode.PermissionDenied, client.ReadFileAsync(new ReadFileRequest { Context = Context(runToken: "forged"), Path = "README.md" }, cancellationToken: Ct).ResponseAsync);
        await AssertStatus(StatusCode.PermissionDenied, client.ReadFileAsync(new ReadFileRequest { Context = Context(attempt: 2, runToken: SandboxRunTokens.Derive(Key, lease.SandboxId, RunId, 2)), Path = "README.md" }, cancellationToken: Ct).ResponseAsync);
        // The Reproducer's mode has no run_command or edit tool.
        RunCommandRequest command = new() { Context = Context() };
        command.Argv.AddRange(["cat", "README.md"]);
        await AssertStatus(StatusCode.FailedPrecondition, client.RunCommandAsync(command, cancellationToken: Ct).ResponseAsync);
        // Single-use: no other run can bind this pod.
        BindRequest hijack = new() { Context = Context(runToken: ""), RunTokenSha256 = new string('a', 64), Mode = WorkspaceMode.Writable };
        hijack.Context.AgentRunId = "ar_01JC4V2D8F0H2K4M6P8R0T2V4Y";
        await AssertStatus(StatusCode.FailedPrecondition, client.BindAsync(hijack, cancellationToken: Ct).ResponseAsync);

        ChangesetExtraction extraction = await _activities.ExtractChangesetAsync(new ChangesetExtractionRequest(_scope, lease));
        Assert.Equal(1, extraction.FilesChanged);
        Assert.Equal(1, extraction.DiffLines);
        string diff = Encoding.UTF8.GetString(await _store.GetContentAsync(extraction.ChangesetRef, Ct));
        Assert.Contains("+++ b/tests/App.Tests/ReproTests.cs", diff, StringComparison.Ordinal);

        await _activities.ReleaseSandboxAsync(new SandboxReleaseRequest(_scope.Tenant, _scope.CaseId));
        Assert.Empty(await _provisioner.ListAsync(SandboxQuery.All, Ct));
        await _activities.ReleaseSandboxAsync(new SandboxReleaseRequest(_scope.Tenant, _scope.CaseId, lease.SandboxId));
    }

    [Fact]
    public async Task RepoMapAndEvidenceValidationRunOutsideTheSandbox()
    {
        RepoPin pin = await _activities.PinRepoAsync(new PinRepoRequest(_scope, Repo, "main"));
        ArtifactRef map = await _activities.BuildRepoMapAsync(new RepoMapRequest(_scope, pin));
        Assert.Equal(ArtifactTypes.RepoMap, map.Type);
        Assert.Equal(map, await _activities.BuildRepoMapAsync(new RepoMapRequest(_scope, pin)));

        byte[] report = Encoding.UTF8.GetBytes("""{"suspects":[{"id":"s1","path":"src/App/Calculator.cs","lines":"5"},{"id":"s2","path":"src/App/Calculator.cs","lines":"90-99"}]}""");
        StoredArtifact stored = await _store.PutAsync(new ArtifactWrite(_scope, ArtifactTypes.InvestigationReport, new ManifestProducer("agent", "investigator", "1"), _scope.CaseOpenedAt), report, Ct);
        EvidenceValidation validation = await _activities.ValidateEvidenceAsync(new EvidenceValidationRequest(_scope, pin, stored.Ref));
        Assert.Equal(1, validation.ValidCount);
        Assert.Equal(1, validation.DroppedCount);
        Assert.Equal(ArtifactTypes.InvestigationValidation, validation.ValidationRef.Type);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task AssertStatus(StatusCode expected, Task call) =>
        Assert.Equal(expected, (await Assert.ThrowsAsync<RpcException>(() => call)).StatusCode);
}
