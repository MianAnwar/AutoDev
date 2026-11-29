using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Audit;
using AutoDev.Contracts.Tests.Support;
using AutoDev.Data;
using AutoDev.Data.Artifacts;
using AutoDev.Data.Budget;
using AutoDev.Data.Cases;
using AutoDev.Data.Checkpoints;
using AutoDev.Data.Idempotency;
using AutoDev.Data.Inbox;
using AutoDev.Data.KillSwitches;
using AutoDev.Data.Ledger;
using AutoDev.Data.Migrations;
using AutoDev.Data.Outbound;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace AutoDev.Contracts.Tests.Data;

/// <summary>The Npgsql stores against real PostgreSQL (gated by AUTODEV_TEST_PG); same scenarios as the in-memory stores.</summary>
public sealed class PostgresStoreTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly IOptions<DataOptions> DataOptions = Options.Create(new DataOptions());

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..20];

    [Fact]
    public async Task Migrations_apply_once_under_the_advisory_lock()
    {
        NpgsqlDataSource db = pg.Require();
        var migrator = new PostgresMigrator(db, NullLogger<PostgresMigrator>.Instance);

        IReadOnlyList<int>[] concurrent = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => migrator.MigrateAsync(Ct)));

        Assert.All(concurrent, applied => Assert.Empty(applied));
        await using NpgsqlCommand command = db.CreateCommand("SELECT version, sha256 FROM schema_migrations ORDER BY version");
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(Ct);
        var applied = new List<(int, string)>();
        while (await reader.ReadAsync(Ct)) applied.Add((reader.GetInt32(0), reader.GetString(1).Trim()));
        Assert.Equal(MigrationCatalog.All.Select(m => (m.Version, m.Sha256)), applied);
        Assert.Equal([1, 2], applied.Select(a => a.Item1));
    }

    [Fact]
    public async Task Migration_0002_keeps_tokens_out_of_routing_and_derives_the_pr_index()
    {
        NpgsqlDataSource db = pg.Require();
        string key = Unique("slack:T");
        await using (NpgsqlCommand insert = db.CreateCommand(
            "INSERT INTO inbox_events (key, source, blob_ref, body_sha256, received_at, expires_at, actor_token) VALUES ($1, 'slack', 'b', $2, now(), now(), 'tok')"))
        {
            insert.Parameters.AddWithValue(key);
            insert.Parameters.AddWithValue(new string('a', 64));
            await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync(Ct));   // a token without its expiry
        }

        string caseId = $"AD-2026-{Random.Shared.Next(100_000, 999_999)}";
        await new NpgsqlCaseReadModel(db).UpsertAsync(Samples.Status with { Tenant = Unique("tenant"), CaseId = caseId }, Samples.Now, Ct);
        await using NpgsqlCommand read = db.CreateCommand("SELECT pr_repo, pr_number FROM case_read_model WHERE case_id = $1");
        read.Parameters.AddWithValue(caseId);
        await using NpgsqlDataReader reader = await read.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        Assert.Equal(("ssi/timekeeping-api", 812), (reader.GetString(0), reader.GetInt32(1)));
    }

    [Fact]
    public Task Inbox_actor_tokens() => StoreScenarios.InboxActorTokensAsync(new NpgsqlInboxStore(pg.Require()), Unique("slack:T"), Ct);

    [Fact]
    public Task Inbox_backoff() => StoreScenarios.InboxBackoffAsync(new NpgsqlInboxStore(pg.Require()), Unique("slack:T"), Ct);

    [Fact]
    public Task Reopen_by_inbox_key() =>
        StoreScenarios.ReopenByInboxKeyAsync(new NpgsqlCaseThreadStore(pg.Require()), $"slack:T1/C1/{Guid.NewGuid():N}", Unique("slack:T"), Ct);

    [Fact]
    public Task Read_model_pr_index() => StoreScenarios.PrIndexAsync(new NpgsqlCaseReadModel(pg.Require()), Unique("tenant"), Ct);

    [Fact]
    public Task Resume_assertions() => StoreScenarios.ResumeAssertionsAsync(new NpgsqlResumeAssertionStore(pg.Require()), Unique("pc"), Ct);

    [Fact]
    public Task Outbound_posts() => StoreScenarios.OutboundPostsAsync(new NpgsqlOutboundPostStore(pg.Require()), Unique("tenant"), Ct);

    [Fact]
    public async Task Tenant_level_artifacts_over_the_postgres_index()
    {
        var index = new NpgsqlArtifactIndex(pg.Require());
        var store = new ArtifactStore(new InMemoryBlobBackend(), index, Options.Create(new ArtifactStoreOptions { Environment = "test" }));
        ArtifactScope scope = ArtifactScope.ForTenant(Unique("tenant"), TenantAreas.FinOps, new DateOnly(2026, 11, 2));
        var write = new ArtifactWrite(scope, ArtifactTypes.FinOpsCostReport, new ManifestProducer("activity", "FetchClaudeCostReport", "1.0.0"), Samples.Now);

        StoredArtifact first = await store.PutAsync(write, "{\"usd\":341.12}"u8.ToArray(), Ct);
        StoredArtifact again = await store.PutAsync(write, "{\"usd\":341.12}"u8.ToArray(), Ct);

        Assert.Equal((first.Ref, true), (again.Ref, again.AlreadyExisted));
        Assert.Equal($"test/tenant/finops/2026/11/02/finops.cost_report/{first.Ref.Sha256}.json", first.Location.Name);
        Assert.Equal(ArtifactScope.TenantLevelCaseId, (await store.GetManifestAsync(first.Ref.Id, Ct))!.CaseId);
    }

    [Fact]
    public Task Inbox() => StoreScenarios.InboxAsync(new NpgsqlInboxStore(pg.Require()), Unique("slack:T"), Ct);

    [Fact]
    public Task Case_threads() => StoreScenarios.CaseThreadsAsync(new NpgsqlCaseThreadStore(pg.Require()), $"slack:T1/C1/{Guid.NewGuid():N}", Ct);

    [Fact]
    public Task Idempotency_keys() => StoreScenarios.IdempotencyAsync(new NpgsqlIdempotencyStore(pg.Require()), Unique("AD-2026-004211:plan"), Ct);

    [Fact]
    public Task Checkpoints() => StoreScenarios.CheckpointsAsync(new NpgsqlCheckpointStore(pg.Require()), Unique("ar"), Ct);

    [Fact]
    public Task Ledger() => StoreScenarios.LedgerAsync(new NpgsqlLedgerStore(pg.Require()), Unique("tenant"), Ct);

    [Fact]
    public async Task Ledger_chain_stays_valid_with_concurrent_writers()
    {
        NpgsqlDataSource db = pg.Require();
        string tenant = Unique("tenant");
        ILedgerStore[] writers = [new NpgsqlLedgerStore(db), new NpgsqlLedgerStore(db), new NpgsqlLedgerStore(db)];

        await Task.WhenAll(Enumerable.Range(0, 60).Select(n => writers[n % 3].AppendAsync(new LedgerEventInput(tenant, Samples.CaseId, $"c-{n}",
            Contracts.Model.ActorKind.System, "autodev-integrations", "chat.posted", null, null, null, null, null, Samples.Now.AddMilliseconds(n)), Ct)));

        LedgerVerification verification = await writers[0].VerifyAsync(tenant, Ct);
        Assert.True(verification.Valid, verification.Reason);
        Assert.Equal(60, verification.Count);

        await using NpgsqlCommand tamper = db.CreateCommand("UPDATE ledger_events SET action = 'gate.decided' WHERE tenant = $1 AND seq = 30");
        tamper.Parameters.AddWithValue(tenant);
        await tamper.ExecuteNonQueryAsync(Ct);
        LedgerVerification broken = await writers[0].VerifyAsync(tenant, Ct);
        Assert.Equal((false, 30L, "hash_mismatch"), (broken.Valid, broken.FirstInvalidSeq, broken.Reason));
    }

    [Fact]
    public Task Case_transitions()
    {
        NpgsqlDataSource db = pg.Require();
        return StoreScenarios.TransitionsAsync(new NpgsqlCaseTransitionRecorder(db), new NpgsqlCaseReadModel(db), new NpgsqlOutboxStore(db),
            new NpgsqlLedgerStore(db), Unique("tenant"), $"AD-2026-{Random.Shared.Next(100_000, 999_999)}", Ct);
    }

    [Fact]
    public Task Budget() => StoreScenarios.BudgetAsync(new NpgsqlBudgetLedger(pg.Require(), DataOptions), Unique("tenant"), "AD-2026-004211", Ct);

    [Fact]
    public Task Tenant_budget_lanes() => StoreScenarios.TenantLanesAsync(new NpgsqlBudgetLedger(pg.Require(), DataOptions), Unique("tenant"), Ct);

    [Fact]
    public Task Kill_switches() => StoreScenarios.KillSwitchesAsync(new NpgsqlKillSwitchStore(pg.Require()), $"ssi/{Unique("repo")}", Ct);

    [Fact]
    public async Task Artifact_store_over_the_postgres_index()
    {
        var index = new NpgsqlArtifactIndex(pg.Require());
        var store = new ArtifactStore(new InMemoryBlobBackend(), index, Options.Create(new ArtifactStoreOptions { Environment = "test" }));
        ArtifactScope scope = Samples.Scope with { Tenant = Unique("tenant") };
        var write = new ArtifactWrite(scope, ArtifactTypes.ImplChangeset, new ManifestProducer("agent", "implementer", "3.2.0"), Samples.Now, [Samples.Ref(ArtifactTypes.PlanOptions)]);

        StoredArtifact first = await store.PutAsync(write, "diff --git a/x b/x\n"u8.ToArray(), Ct);
        StoredArtifact again = await store.PutAsync(write, "diff --git a/x b/x\n"u8.ToArray(), Ct);

        Assert.True(again.AlreadyExisted);
        Assert.Equal(first.Ref, again.Ref);
        Assert.Equal("diff --git a/x b/x\n"u8.ToArray(), await store.GetContentAsync(first.Ref, Ct));
        ArtifactManifest manifest = (await store.GetManifestAsync(first.Ref.Id, Ct))!;
        Assert.Equal(first.Manifest with { Inputs = manifest.Inputs }, manifest);
        Assert.Equal(first.Manifest.Inputs, manifest.Inputs);
        Assert.Equal(1, await store.MarkSupersededAsync([first.Ref.Id], "case/AD-2026-004211/implement/a3", Ct));
        Assert.Equal("case/AD-2026-004211/implement/a3", (await store.GetManifestAsync(first.Ref.Id, Ct))!.SupersededBy);
        Assert.Equal(1, await store.PurgeExpiredAsync(scope.Tenant, new DateOnly(2028, 1, 1), 10, Ct));
        Assert.Null(await index.FindAsync(first.Ref.Id, Ct));
    }
}
