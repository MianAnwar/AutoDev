using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Model;
using AutoDev.Data;
using AutoDev.Data.Artifacts;
using AutoDev.Sandbox.Controller;
using AutoDev.Sandbox.Controller.Client;
using AutoDev.Sandbox.Controller.Lifecycle;
using AutoDev.Sandbox.Controller.Provisioning;
using AutoDev.Sandbox.Controller.Repos;
using AutoDev.Sandbox.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Temporalio.Exceptions;

namespace AutoDev.Sandbox.Tests.Controller;

/// <summary>
/// Release by case, the TTL reaper, stored-patch handling, writable scopes, re-acquire refusals and the current binding
/// (spec Sections 5.3, 5.4, 10.2 and 10.7).
/// </summary>
public sealed class LifecycleTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 9, 0, 0, TimeSpan.Zero);
    private readonly FakeTimeProvider _time = new(Now);
    private readonly FakeSandboxProvisioner _provisioner = new();
    private readonly IOptions<SandboxOptions> _options = Options.Create(new SandboxOptions { RunTokenKey = Convert.ToBase64String(new byte[32]) });

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ReaperDeletesOnlyPodsPastExpiryPlusGrace()
    {
        Seed("sbx-000000000001", "AD-2026-000001", Now.AddMinutes(-16));
        Seed("sbx-000000000002", "AD-2026-000002", Now.AddMinutes(-14));
        Seed("sbx-000000000003", "AD-2026-000003", Now.AddHours(1));
        Seed("sbx-000000000004", "AD-2026-000004", DateTimeOffset.MinValue);
        var reaper = new SandboxTtlReaper(_provisioner, _options, _time, NullLogger<SandboxTtlReaper>.Instance);

        Assert.Equal(2, await reaper.ReapOnceAsync(Ct));
        Assert.Equal(["sbx-000000000002", "sbx-000000000003"], (await _provisioner.ListAsync(SandboxQuery.All, Ct)).Select(s => s.SandboxId));
    }

    [Fact]
    public async Task ReleaseDestroysOneOrEverySandboxOfTheCaseAndIsIdempotent()
    {
        Seed("sbx-00000000000a", "AD-2026-004211", Now.AddHours(1));
        Seed("sbx-00000000000b", "AD-2026-004211", Now.AddHours(1));
        Seed("sbx-00000000000c", "AD-2026-009999", Now.AddHours(1));
        SandboxLifecycle lifecycle = Lifecycle();

        await lifecycle.ReleaseAsync(new SandboxReleaseRequest("ssi-core", "AD-2026-004211", "sbx-00000000000a"), Ct);
        Assert.Equal(["sbx-00000000000b", "sbx-00000000000c"], (await _provisioner.ListAsync(SandboxQuery.All, Ct)).Select(s => s.SandboxId));
        await lifecycle.ReleaseAsync(new SandboxReleaseRequest("ssi-core", "AD-2026-004211"), Ct);
        await lifecycle.ReleaseAsync(new SandboxReleaseRequest("ssi-core", "AD-2026-004211"), Ct);
        Assert.Equal(["sbx-00000000000c"], (await _provisioner.ListAsync(SandboxQuery.All, Ct)).Select(s => s.SandboxId));
    }

    [Fact]
    public void PatchContentByArtifactType()
    {
        byte[] diff = "diff --git a/x b/x\n"u8.ToArray();
        Assert.Equal(diff, SandboxLifecycle.PatchContent(new ArtifactRef("art_0", "s", ArtifactTypes.AgentWorkspacePatch), diff));
        Assert.Equal(diff, SandboxLifecycle.PatchContent(new ArtifactRef("art_1", "s", ArtifactTypes.ReproPatch), diff));
        byte[] checkpoint = System.Text.Encoding.UTF8.GetBytes($$"""{"turn":7,"workspacePatch":"{{Convert.ToBase64String(diff)}}"}""");
        Assert.Equal(diff, SandboxLifecycle.PatchContent(new ArtifactRef("art_2", "s", ArtifactTypes.AgentCheckpoint), checkpoint));
        var error = Assert.Throws<ApplicationFailureException>(() => SandboxLifecycle.PatchContent(new ArtifactRef("art_3", "s", ArtifactTypes.PlanOptions), diff));
        Assert.Equal(ErrorTypes.UnsupportedPatch, error.ErrorType);
        Assert.True(error.NonRetryable);
    }

    [Fact]
    public void WritableGlobsFollowTheMode()
    {
        Assert.Empty(SandboxLifecycle.WritableGlobs(SandboxMode.ReadOnly));
        Assert.Equal(["tests/**"], SandboxLifecycle.WritableGlobs(SandboxMode.TestsOverlay));
        Assert.Empty(SandboxLifecycle.WritableGlobs(SandboxMode.Verify));
        Assert.Equal(["**"], SandboxLifecycle.WritableGlobs(Request(SandboxMode.Writable)));
    }

    [Fact]
    public void WritablePodsBindTheirScope()
    {
        SandboxRequest implementer = Request(SandboxMode.Writable) with { WritableScope = ["src/App/**", "tests/**", "tests/**"] };
        Assert.Equal(["src/App/**", "tests/**"], SandboxLifecycle.WritableGlobs(implementer));

        foreach (SandboxRequest invalid in new[]
        {
            Request(SandboxMode.TestsOverlay) with { WritableScope = ["src/**"] },
            Request(SandboxMode.Writable) with { WritableScope = ["../outside/**"] },
            Request(SandboxMode.Writable) with { WritableScope = ["/etc/**"] },
            Request(SandboxMode.Writable) with { WritableScope = ["src\\App\\**"] },
            Request(SandboxMode.Writable) with { WritableScope = [""] },
            Request(SandboxMode.Writable) with { WritableScope = Enumerable.Range(0, SandboxLifecycle.MaxWritableGlobs + 1).Select(i => $"src/{i}/**").ToList() },
        })
        {
            var error = Assert.Throws<ApplicationFailureException>(() => SandboxLifecycle.WritableGlobs(invalid));
            Assert.Equal(ErrorTypes.BadRequest, error.ErrorType);
            Assert.True(error.NonRetryable);
        }
    }

    [Fact]
    public async Task ReacquireRefusesAMismatchedRunOrAnAttemptThatIsNotNewer()
    {
        SandboxLifecycle lifecycle = Lifecycle();
        SandboxLease lease = Lease("sbx-00000000000a", attempt: 2);

        Assert.Equal(SandboxAttemptApi.RunMismatch, (await lifecycle.ReacquireAsync(Reacquire(lease, 3) with { AgentRunId = "ar_01JC4V2D8F0H2K4M6P8R0T2V4Y" }, Ct)).Refusal);
        Assert.Equal(SandboxAttemptApi.StaleAttempt, (await lifecycle.ReacquireAsync(Reacquire(lease, 2), Ct)).Refusal);
        Assert.Equal(SandboxAttemptApi.StaleAttempt, (await lifecycle.ReacquireAsync(Reacquire(lease, 1), Ct)).Refusal);

        // The controller's own binding: a pod of the run is already on a later attempt, so attempt 3 is stale and the
        // newer pod survives.
        Seed("sbx-00000000000b", Case, Now.AddHours(1), attempt: 4, SandboxMode.Writable);
        Assert.Equal(SandboxAttemptApi.StaleAttempt, (await lifecycle.ReacquireAsync(Reacquire(lease, 3), Ct)).Refusal);
        Assert.Single(await _provisioner.ListAsync(new SandboxQuery(RunId: RunId), Ct));

        // A run of another case is refused without touching its pods.
        Seed("sbx-00000000000c", "AD-2026-009999", Now.AddHours(1), attempt: 1, SandboxMode.Writable, runId: "ar_01JC4V2D8F0H2K4M6P8R0T2V4Z");
        SandboxLease other = Lease("sbx-00000000000c", attempt: 1) with { RunId = "ar_01JC4V2D8F0H2K4M6P8R0T2V4Z" };
        Assert.Equal(SandboxAttemptApi.RunMismatch, (await lifecycle.ReacquireAsync(Reacquire(other, 2), Ct)).Refusal);
        Assert.Equal(2, (await _provisioner.ListAsync(SandboxQuery.All, Ct)).Count);
    }

    [Fact]
    public async Task ReacquireIsIdempotentForTheSameAttemptAndDeletesOlderPods()
    {
        Seed("sbx-00000000000a", Case, Now.AddHours(1), attempt: 1, SandboxMode.Writable);
        Seed("sbx-00000000000b", Case, Now.AddHours(1), attempt: 2, SandboxMode.Writable);
        SandboxLifecycle lifecycle = Lifecycle();

        SandboxReacquireOutcome outcome = await lifecycle.ReacquireAsync(Reacquire(Lease("sbx-00000000000a", attempt: 1), 2), Ct);

        Assert.Null(outcome.Refusal);
        Assert.Equal("sbx-00000000000b", outcome.Lease!.SandboxId);
        Assert.Equal(2, outcome.Lease.Attempt);
        Assert.Equal(["sbx-00000000000b"], (await _provisioner.ListAsync(SandboxQuery.All, Ct)).Select(s => s.SandboxId));
    }

    [Fact]
    public async Task TheCurrentLeaseIsTheRunsNewestReadyPodOfTheCase()
    {
        SandboxLifecycle lifecycle = Lifecycle();
        SandboxLease first = Lease("sbx-00000000000a", attempt: 1);
        Assert.Same(first, await lifecycle.CurrentLeaseAsync(_scope, first, Ct));

        Seed("sbx-00000000000b", Case, Now.AddHours(1), attempt: 2, SandboxMode.Writable);
        Seed("sbx-00000000000c", Case, Now.AddHours(1), attempt: 3, SandboxMode.ReadOnly);
        Seed("sbx-00000000000d", "AD-2026-009999", Now.AddHours(1), attempt: 5, SandboxMode.Writable);
        SandboxLease current = await lifecycle.CurrentLeaseAsync(_scope, first, Ct);
        Assert.Equal(("sbx-00000000000b", 2, RunId), (current.SandboxId, current.Attempt, current.RunId));
        Assert.Equal("fake://sbx-00000000000b", current.Endpoint);
    }

    [Fact]
    public void TheDenyListComesFromThePolicyBundleAndAnInvalidOneIsNonRetryable()
    {
        Assert.Equal(["**/fixtures/phi/**", "**/TestData/Patients/**", "**/*.phi.json"], Lifecycle().DeniedReadGlobs());
        Assert.Empty(Lifecycle(SamplePolicy.WithDenyList()).DeniedReadGlobs());
        var error = Assert.Throws<ApplicationFailureException>(() => Lifecycle(SamplePolicy.WithDenyList("**/ok/**", "../escape/**")).DeniedReadGlobs());
        Assert.Equal(ErrorTypes.BadRequest, error.ErrorType);
        Assert.True(error.NonRetryable);
    }

    private const string RunId = "ar_01JC4V2D8F0H2K4M6P8R0T2V4X";
    private const string Case = "AD-2026-004211";
    private readonly ArtifactScope _scope = new("ssi-core", Case, Now, "40-implement", "a1");
    private static readonly RepoPin Pin = new(new RepoId("ssi", "sample-service"), "main", new string('a', 40), Now);

    private SandboxRequest Request(SandboxMode mode) => new(_scope, RunId, 1, mode, Pin);

    private SandboxReacquireRequest Reacquire(SandboxLease previous, int attempt) => new(_scope, RunId, previous, attempt, Pin);

    private static SandboxLease Lease(string id, int attempt) =>
        new(id, $"fake://{id}", SandboxMode.Writable, RunId, attempt, Now.AddHours(1), "fake");

    private void Seed(string id, string caseId, DateTimeOffset expiresAt, int attempt = 1, SandboxMode mode = SandboxMode.ReadOnly, string runId = RunId) =>
        _provisioner.Seed(new ProvisionedSandbox(id, $"fake://{id}", "fake", "ssi-core", caseId, runId, attempt, mode, expiresAt, Ready: true));

    private SandboxLifecycle Lifecycle(AutoDev.Policy.IPolicySource? policy = null)
    {
        var store = new ArtifactStore(new InMemoryBlobBackend(), new InMemoryArtifactIndex(), Options.Create(new ArtifactStoreOptions()));
        var git = new GitProcess(_options);
        var fetcher = new GitRepoFetcher(git, new LocalRepoRemote(_options), new BundleCache(_options), _options, _time);
        var connector = new SandboxdConnector(_options, new ConfigurationRunTokenKeyProvider(_options), allowPlainHttp: true);
        return new SandboxLifecycle(_provisioner, fetcher, connector, store, policy ?? SamplePolicy.Source, _options, _time, NullLogger<SandboxLifecycle>.Instance);
    }
}
