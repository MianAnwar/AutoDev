using System.Text;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Tests.Support;
using AutoDev.Data;
using AutoDev.Data.Artifacts;
using AutoDev.Data.Ledger;
using Microsoft.Extensions.Options;

namespace AutoDev.Contracts.Tests.Data;

/// <summary>Content-addressed, write-once artifacts (spec Sections 6.1 to 6.4).</summary>
public sealed class ArtifactStoreTests : IDisposable
{
    private static readonly ManifestProducer Producer = new("agent", "implementer", "3.2.0", Model: "claude-opus-5-5", Effort: "high");
    private readonly string _root = Path.Combine(Path.GetTempPath(), "autodev-artifacts-" + Guid.NewGuid().ToString("N"));
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static IOptions<ArtifactStoreOptions> Options() => Microsoft.Extensions.Options.Options.Create(
        new ArtifactStoreOptions { Environment = "prod", EncryptionKeyIds = { ["clean"] = "kv-autodev-clean-cmk/7" } });

    private static ArtifactWrite Write(string type, ArtifactScope? scope = null) =>
        new(scope ?? Samples.Scope, type, Producer, Samples.Now, [Samples.Ref(ArtifactTypes.PlanOptions)], "case/AD-2026-004211/implement/a2", "run-1",
            new ManifestUsage(32100, 61500, 0, 1186000, 27400, 1.2211m), DataClasses.InternalCode, Redaction: "n/a (repo content)");

    [Fact]
    public async Task Put_and_get_round_trip_with_a_full_manifest()
    {
        var store = new ArtifactStore(new InMemoryBlobBackend(), new InMemoryArtifactIndex(), Options());
        byte[] diff = Encoding.UTF8.GetBytes("diff --git a/src/a.cs b/src/a.cs\n");

        StoredArtifact stored = await store.PutAsync(Write(ArtifactTypes.ImplChangeset), diff, Ct);

        Assert.False(stored.AlreadyExisted);
        Assert.StartsWith("art_", stored.Ref.Id);
        Assert.Equal($"prod/cases/2026/11/AD-2026-004211/40-implement/a2/impl.changeset/{stored.Ref.Sha256}.diff", stored.Location.Name);
        Assert.Equal(diff, await store.GetContentAsync(stored.Ref, Ct));
        ArtifactManifest manifest = (await store.GetManifestAsync(stored.Ref.Id, Ct))!;
        Assert.Equal(("implement", 2, "text/x-diff", TrustLabel.UntrustedDerived), (manifest.Phase, manifest.Attempt, manifest.MediaType, manifest.Classification.Trust));
        Assert.Equal(new DateOnly(2027, 11, 3), manifest.Retention.Until);
        Assert.Equal("kv-autodev-clean-cmk/7", manifest.Encryption!.KeyId);
        Assert.Equal(diff.Length, manifest.Bytes);
        Assert.Contains("\"trust\":\"untrusted-derived\"", System.Text.Json.JsonSerializer.Serialize(manifest, ArtifactJson.Options));
    }

    [Fact]
    public async Task Same_content_returns_the_same_artifact_and_a_new_attempt_gets_a_new_one()
    {
        var store = new ArtifactStore(new InMemoryBlobBackend(), new InMemoryArtifactIndex(), Options());
        byte[] content = "{\"status\":\"done\"}"u8.ToArray();

        StoredArtifact first = await store.PutAsync(Write(ArtifactTypes.ImplResult), content, Ct);
        StoredArtifact again = await store.PutAsync(Write(ArtifactTypes.ImplResult), content, Ct);
        StoredArtifact nextAttempt = await store.PutAsync(Write(ArtifactTypes.ImplResult, Samples.Scope with { AttemptLabel = "a3" }), content, Ct);

        Assert.True(again.AlreadyExisted);
        Assert.Equal(first.Ref, again.Ref);
        Assert.NotEqual(first.Ref.Id, nextAttempt.Ref.Id);
        Assert.Equal(first.Ref.Sha256, nextAttempt.Ref.Sha256);
    }

    [Fact]
    public async Task Tenant_level_cost_reports_are_stored_outside_any_case()
    {
        var store = new ArtifactStore(new InMemoryBlobBackend(), new InMemoryArtifactIndex(), Options());
        ArtifactScope scope = ArtifactScope.ForTenant(Samples.Tenant, TenantAreas.FinOps, new DateOnly(2026, 11, 2));
        var write = new ArtifactWrite(scope, ArtifactTypes.FinOpsCostReport, new ManifestProducer("activity", "FetchClaudeCostReport", "1.0.0"), Samples.Now);

        StoredArtifact report = await store.PutAsync(write, "{\"usd\":341.12}"u8.ToArray(), Ct);

        Assert.Equal($"prod/tenant/finops/2026/11/02/finops.cost_report/{report.Ref.Sha256}.json", report.Location.Name);
        Assert.Equal((ArtifactScope.TenantLevelCaseId, "finops", 1), (report.Manifest.CaseId, report.Manifest.Phase, report.Manifest.Attempt));
        Assert.True((await store.PutAsync(write, "{\"usd\":341.12}"u8.ToArray(), Ct)).AlreadyExisted);
        await Assert.ThrowsAsync<ArgumentException>(() => store.PutAsync(write with { Type = ArtifactTypes.PlanOptions }, "{}"u8.ToArray(), Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => store.PutAsync(write with { Scope = Samples.Scope }, "{}"u8.ToArray(), Ct));
    }

    [Fact]
    public async Task Restricted_types_are_named_by_id_and_phi_is_refused_elsewhere()
    {
        var store = new ArtifactStore(new InMemoryBlobBackend(), new InMemoryArtifactIndex(), Options());
        StoredArtifact raw = await store.PutAsync(Write(ArtifactTypes.ChatRawEvent) with { Phi = true, DataClass = DataClasses.Phi }, "{}"u8.ToArray(), Ct);
        Assert.Equal("restricted", raw.Location.Container);
        Assert.EndsWith($"/raw/{raw.Ref.Id}.json", raw.Location.Name);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.PutAsync(Write(ArtifactTypes.IntakeCaseBrief) with { Phi = true }, "{}"u8.ToArray(), Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => store.PutAsync(Write("made.up"), "{}"u8.ToArray(), Ct));
    }

    [Fact]
    public async Task Tampered_bytes_fail_with_hash_mismatch_and_worm_blobs_are_locked()
    {
        var backend = new FileSystemBlobBackend(_root);
        var store = new ArtifactStore(backend, new InMemoryArtifactIndex(), Options());
        StoredArtifact decision = await store.PutAsync(Write(ArtifactTypes.GateDecision, ArtifactScope.ForGate("ssi-core", Samples.CaseId, Samples.Now, 2)),
            "{\"status\":\"Approved\"}"u8.ToArray(), Ct);
        string path = Path.Combine(_root, decision.Location.Tenant, decision.Location.Container, decision.Location.Name);
        Assert.True(File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly));
        Assert.Equal(RetentionClass.Governance, decision.Manifest.Retention.Class);
        Assert.Equal(TrustLabel.HumanVerified, decision.Manifest.Classification.Trust);

        File.SetAttributes(path, FileAttributes.Normal);
        await File.WriteAllTextAsync(path, "{\"status\":\"Rejected\"}", Ct);
        var error = await Assert.ThrowsAsync<ArtifactHashMismatchException>(() => store.GetContentAsync(decision.Ref, Ct));
        Assert.Equal(ErrorTypes.HashMismatch, error.ErrorType);
        await Assert.ThrowsAsync<ArtifactHashMismatchException>(() => store.GetContentAsync(decision.Ref with { Sha256 = new string('0', 64) }, Ct));
    }

    [Fact]
    public async Task Attempt_manifest_is_write_once_supersede_marks_and_purge_respects_retention()
    {
        var index = new InMemoryArtifactIndex();
        var store = new ArtifactStore(new InMemoryBlobBackend(), index, Options());
        StoredArtifact manifest = await store.PutAsync(Write(ArtifactTypes.CaseManifest), "[1]"u8.ToArray(), Ct);
        Assert.EndsWith("/40-implement/a2/manifest.json", manifest.Location.Name);
        await Assert.ThrowsAsync<ArtifactConflictException>(() => store.PutAsync(Write(ArtifactTypes.CaseManifest), "[2]"u8.ToArray(), Ct));

        StoredArtifact old = await store.PutAsync(Write(ArtifactTypes.PlanOptions), "{\"v\":1}"u8.ToArray(), Ct);
        Assert.Equal(1, await store.MarkSupersededAsync([old.Ref.Id], "case/AD-2026-004211/plan/v2", Ct));
        Assert.Equal(0, await store.MarkSupersededAsync([old.Ref.Id], "case/AD-2026-004211/plan/v2", Ct));
        Assert.Equal("case/AD-2026-004211/plan/v2", (await store.GetManifestAsync(old.Ref.Id, Ct))!.SupersededBy);

        Assert.Equal(0, await store.PurgeExpiredAsync("ssi-core", new DateOnly(2027, 1, 1), 100, Ct));
        Assert.Equal(2, await store.PurgeExpiredAsync("ssi-core", new DateOnly(2028, 1, 1), 100, Ct));
        Assert.Null(await store.GetManifestAsync(old.Ref.Id, Ct));
    }

    [Fact]
    public async Task Ledger_anchor_is_written_once_per_hour_and_head()
    {
        var ledger = new InMemoryLedgerStore();
        var blobs = new InMemoryBlobBackend();
        var anchors = new LedgerAnchorService(ledger, blobs);
        Assert.Null(await anchors.AnchorAsync("ssi-core", Samples.Now, Ct));

        await ledger.AppendAsync(new Contracts.Audit.LedgerEventInput("ssi-core", null, "cfg-1", ActorKind.System, "ops", "flag.changed", null, null, null, null, null, Samples.Now), Ct);
        LedgerAnchor? anchor = await anchors.AnchorAsync("ssi-core", Samples.Now, Ct);
        Assert.Equal((1L, "2026/11/03/15.anchor.json"), (anchor!.Seq, anchor.BlobName));
        Assert.NotNull(await blobs.ReadAsync(new BlobLocation("ssi-core", ArtifactPaths.LedgerAnchorContainer, anchor.BlobName), Ct));
        Assert.Null(await anchors.AnchorAsync("ssi-core", Samples.Now.AddMinutes(30), Ct));
    }

    public void Dispose()
    {
        if (!Directory.Exists(_root)) return;
        foreach (string file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_root, recursive: true);
    }
}
