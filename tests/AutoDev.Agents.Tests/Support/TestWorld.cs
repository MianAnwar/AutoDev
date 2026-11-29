using AutoDev.Activities.LlmSteps;
using AutoDev.Activities.LlmSteps.Claude;
using AutoDev.Activities.LlmSteps.Config;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Model;
using AutoDev.Data;
using AutoDev.Data.Artifacts;
using AutoDev.Data.Budget;
using AutoDev.Data.Checkpoints;
using AutoDev.Data.Idempotency;
using AutoDev.Data.KillSwitches;
using AutoDev.Policy;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace AutoDev.Agents.Tests.Support;

/// <summary>In-memory stores, the sample policy and config, and common case data for one test.</summary>
internal sealed class TestWorld
{
    public static readonly PolicyBundle Policy = PolicyLoader.LoadDirectory(TestPaths.PolicyDir);
    public static readonly ConfigBundle Config = ConfigBundleLoader.Load(TestPaths.ConfigDir);
    public static readonly byte[] RunTokenKey = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
    public const string Tenant = "ssi-core";
    public const string CaseId = "AD-2026-004211";

    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 11, 24, 15, 0, 0, TimeSpan.Zero));
    public IArtifactStore Artifacts { get; } = new ArtifactStore(new InMemoryBlobBackend(), new InMemoryArtifactIndex(), Options.Create(new ArtifactStoreOptions()));
    public InMemoryBudgetLedger Budget { get; } = new(Options.Create(new DataOptions { DefaultCaseCapUsd = 40m }));
    public InMemoryCheckpointStore Checkpoints { get; } = new();
    public InMemoryIdempotencyStore Idempotency { get; } = new();
    public InMemoryKillSwitchStore KillSwitches { get; } = new();
    public ScriptedLlmClient Llm { get; } = new();

    public IPolicySource PolicySource { get; } = new StaticPolicy(Policy);
    public IConfigBundleSource ConfigSource { get; } = new StaticConfig(Config);
    public IOptions<LlmOptions> LlmOptions { get; } = Options.Create(new LlmOptions { ConfigPath = TestPaths.ConfigDir, MaxRetries = 0 });

    public static RepoPin Pin { get; } = new(new RepoId("ssi", "timekeeping-api"), "main", "3f9a1c27d4e5", new DateTimeOffset(2026, 11, 24, 14, 0, 0, TimeSpan.Zero));

    public static ArtifactScope Scope(PhaseKind phase = PhaseKind.Investigate, string attempt = "a1") =>
        ArtifactScope.ForPhase(Tenant, CaseId, new DateTimeOffset(2026, 11, 24, 13, 0, 0, TimeSpan.Zero), phase, attempt);

    /// <summary>Stores a test input artifact.</summary>
    public async Task<ArtifactRef> PutAsync(string type, string content, ArtifactScope? scope = null, TrustLabel? trust = null) =>
        (await Artifacts.PutAsync(new ArtifactWrite(scope ?? Scope(), type, new ManifestProducer("test", "fixture", "1"), Time.GetUtcNow(), Trust: trust),
            System.Text.Encoding.UTF8.GetBytes(content))).Ref;

    private sealed class StaticPolicy(PolicyBundle bundle) : IPolicySource
    {
        public PolicyBundle Current => bundle;
    }

    private sealed class StaticConfig(ConfigBundle bundle) : IConfigBundleSource
    {
        public ConfigBundle Current => bundle;
    }
}
