using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Audit;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Tests.Support;
using AutoDev.Data.Budget;
using AutoDev.Data.Cases;
using AutoDev.Data.Checkpoints;
using AutoDev.Data.Idempotency;
using AutoDev.Data.Inbox;
using AutoDev.Data.KillSwitches;
using AutoDev.Data.Ledger;
using AutoDev.Data.Outbound;

namespace AutoDev.Contracts.Tests.Data;

/// <summary>
/// Behaviour every store implementation must show. The in-memory tests and the gated PostgreSQL tests run the same
/// scenarios, so both implementations are held to one contract.
/// </summary>
public static class StoreScenarios
{
    private static readonly DateTimeOffset Now = Samples.Now;

    public static async Task InboxAsync(IInboxStore inbox, string prefix, CancellationToken ct)
    {
        var row = new InboxRow($"{prefix}:Ev1", "slack", "restricted/inbox/1.json", new string('a', 64), Now, "{\"team\":\"T1\"}", Now.AddHours(25));
        Assert.True(await inbox.TryInsertAsync(row, ct));
        Assert.False(await inbox.TryInsertAsync(row, ct));

        IReadOnlyList<InboxEntry> claimed = await inbox.ClaimPendingAsync(10, TimeSpan.FromMinutes(1), Now, ct);
        Assert.Contains(claimed, e => e.Row.Key == row.Key);
        Assert.DoesNotContain(await inbox.ClaimPendingAsync(10, TimeSpan.FromMinutes(1), Now.AddSeconds(10), ct), e => e.Row.Key == row.Key);

        for (int i = 1; i < IInboxStore.MaxDispatchAttempts; i++) Assert.Equal(InboxStatus.Pending, await inbox.RecordFailureAsync(row.Key, "TemporalUnavailable", Now, ct));
        Assert.Equal(InboxStatus.Parked, await inbox.RecordFailureAsync(row.Key, "TemporalUnavailable", Now, ct));

        var second = row with { Key = $"{prefix}:Ev2" };
        await inbox.TryInsertAsync(second, ct);
        await inbox.MarkDispatchedAsync(second.Key, Samples.CaseId, Now, ct);
        InboxEntry? dispatched = await inbox.GetAsync(second.Key, ct);
        Assert.Equal(InboxStatus.Dispatched, dispatched!.Status);
        Assert.Equal(Samples.CaseId, dispatched.CaseId);
        Assert.Equal(row.ToRef() with { InboxId = second.Key }, dispatched.Row.ToRef());
        Assert.True(await inbox.PurgeExpiredAsync(Now.AddDays(2), ct) >= 2);
        Assert.Null(await inbox.GetAsync(row.Key, ct));
    }

    public static async Task CaseThreadsAsync(ICaseThreadStore threads, string threadKey, CancellationToken ct)
    {
        CaseThreadResult first = await threads.GetOrCreateAsync(threadKey, Samples.Tenant, Now, ct);
        CaseThreadResult again = await threads.GetOrCreateAsync(threadKey, Samples.Tenant, Now, ct);
        Assert.True(first.Created);
        Assert.False(again.Created);
        Assert.Equal(first.Thread.CaseId, again.Thread.CaseId);
        Assert.True(Identifiers.IsCaseId(first.Thread.CaseId));

        CaseThread reopened = await threads.ReopenAsync(threadKey, Now.AddDays(3), ct);
        Assert.Equal(first.Thread.CaseId, reopened.ReopenOf);
        Assert.NotEqual(first.Thread.CaseId, reopened.CaseId);
        Assert.Equal(reopened.CaseId, (await threads.FindByThreadAsync(threadKey, ct))!.CaseId);
        Assert.Equal(threadKey, (await threads.FindByCaseAsync(first.Thread.CaseId, ct))!.ThreadKey);
    }

    public static async Task IdempotencyAsync(IIdempotencyStore store, string key, CancellationToken ct)
    {
        var stored = Samples.Ref("diagnosis.report");
        ArtifactRef winner = await store.PutIfAbsentAsync(key, "llm-step", stored, Now, Now.AddDays(1), ct);
        ArtifactRef loser = await store.PutIfAbsentAsync(key, "llm-step", stored with { Id = "art_other" }, Now, Now.AddDays(1), ct);
        Assert.Equal(stored, winner);
        Assert.Equal(stored, loser);
        Assert.Equal(stored, await store.TryGetAsync<ArtifactRef>(key, ct));
        Assert.True(await store.PurgeExpiredAsync(Now.AddDays(2), ct) >= 1);
        Assert.Null(await store.TryGetAsync(key, ct));
    }

    public static async Task CheckpointsAsync(ICheckpointStore store, string runId, CancellationToken ct)
    {
        ArtifactRef checkpoint = Samples.Ref("agent.checkpoint");
        Assert.True(await store.TryAdvanceAsync(new CheckpointPointer(runId, 1, 5, checkpoint, Now), ct));
        Assert.True(await store.TryAdvanceAsync(new CheckpointPointer(runId, 2, 1, checkpoint, Now), ct));
        Assert.False(await store.TryAdvanceAsync(new CheckpointPointer(runId, 1, 9, checkpoint, Now), ct));     // a stale attempt
        Assert.False(await store.TryAdvanceAsync(new CheckpointPointer(runId, 2, 1, checkpoint, Now), ct));
        CheckpointPointer? latest = await store.GetLatestAsync(runId, ct);
        Assert.Equal((2, 1), (latest!.Attempt, latest.Turn));
        Assert.Equal(checkpoint, latest.Checkpoint);
    }

    public static async Task LedgerAsync(ILedgerStore ledger, string tenant, CancellationToken ct)
    {
        LedgerEventInput Event(int n) => new(tenant, Samples.CaseId, $"k-{n}", ActorKind.System, "autodev-orchestrator", "case.transition",
            "case/AD-2026-004211", new string('b', 64), "pol-1", null, null, Now.AddSeconds(n));

        IReadOnlyList<LedgerReceipt> receipts = await ledger.AppendAsync([Event(1), Event(2), Event(2), Event(3)], ct);
        Assert.Equal([1L, 2L, 2L, 3L], receipts.Select(r => r.Seq));
        Assert.Equal([false, false, true, false], receipts.Select(r => r.AlreadyRecorded));
        Assert.True((await ledger.AppendAsync(Event(1), ct)).AlreadyRecorded);

        await Task.WhenAll(Enumerable.Range(10, 20).Select(n => ledger.AppendAsync(Event(n), ct)));
        LedgerVerification verification = await ledger.VerifyAsync(tenant, ct);
        Assert.True(verification.Valid, verification.Reason);
        Assert.Equal(23, verification.Count);
        LedgerHead head = await ledger.GetHeadAsync(tenant, ct);
        Assert.Equal((23L, verification.HeadHash), (head.Seq, head.Hash));
        Assert.Equal(23, (await ledger.ReadCaseAsync(tenant, Samples.CaseId, ct)).Count);
        Assert.Equal([5L, 6L], (await ledger.ReadAsync(tenant, 5, 2, ct)).Select(e => e.Seq));

        await ledger.RecordAnchorAsync(new LedgerAnchor(tenant, head.Seq, head.Hash, head.Seq, Now, "2026/11/03/15.anchor.json"), ct);
        Assert.Equal(head.Seq, (await ledger.GetLastAnchorAsync(tenant, ct))!.Seq);
    }

    public static async Task TransitionsAsync(ICaseTransitionRecorder recorder, ICaseReadModel readModel, IOutboxStore outbox, ILedgerStore ledger,
        string tenant, string caseId, CancellationToken ct)
    {
        CaseStatus status = Samples.Status with { Tenant = tenant, CaseId = caseId };
        var record = new CaseTransitionRecord(tenant, caseId, CaseStateName.Verifying, CaseStateName.Publishing, "outcome:Pass", $"t-{tenant}", Now, status);
        LedgerReceipt first = await recorder.RecordAsync(record, ct);
        LedgerReceipt again = await recorder.RecordAsync(record, ct);
        Assert.False(first.AlreadyRecorded);
        Assert.True(again.AlreadyRecorded);
        Assert.Equal(status.State, (await readModel.GetAsync(caseId, ct))!.State);
        Assert.Contains(await readModel.ListAsync(tenant, nameof(CaseStateName.Implementing), 10, ct), s => s.CaseId == caseId);
        IReadOnlyList<OutboxMessage> messages = await outbox.ReadUnpublishedAsync(100, ct);
        OutboxMessage message = Assert.Single(messages, m => m.Topic == IOutboxStore.CaseTransitionsTopic && m.PayloadJson.Contains(tenant));
        await outbox.MarkPublishedAsync([message.Id], Now, ct);
        Assert.DoesNotContain(await outbox.ReadUnpublishedAsync(100, ct), m => m.Id == message.Id);
        Assert.Equal(CaseTransitions.Action, (await ledger.ReadCaseAsync(tenant, caseId, ct)).Last().Action);
    }

    public static async Task BudgetAsync(IBudgetLedger budget, string tenant, string caseId, CancellationToken ct)
    {
        BudgetReservation Reserve(string key, decimal usd, LlmLane lane = LlmLane.P1) => new(tenant, caseId, "solution-planner", $"{tenant}:{caseId}:{key}", usd, lane, Now);

        BudgetHold hold = await budget.ReserveAsync(Reserve("r-1", 0.80m), ct);
        Assert.Equal(hold, await budget.ReserveAsync(Reserve("r-1", 0.80m), ct));
        CaseBudget reserved = await budget.GetCaseBudgetAsync(tenant, caseId, Now, ct);
        Assert.Equal((0m, 0.80m, 25m), (reserved.SpentUsd, reserved.ReservedUsd, reserved.CapUsd));

        await budget.CommitAsync(hold, new UsageCost(1000, 0, 0, 5000, 2000, 0.045m, "claude-opus-5-5", "req_1"), Now, ct);
        await budget.CommitAsync(hold, new UsageCost(1000, 0, 0, 5000, 2000, 0.045m), Now, ct);     // idempotent
        CaseBudget committed = await budget.GetCaseBudgetAsync(tenant, caseId, Now, ct);
        Assert.Equal((0.045m, 0m), (committed.SpentUsd, committed.ReservedUsd));

        await Assert.ThrowsAsync<BudgetExceededException>(() => budget.ReserveAsync(Reserve("r-2", 30m), ct));
        CaseBudget raised = await budget.AdjustCaseBudgetAsync(
            new CaseBudgetAdjustment(tenant, caseId, 40m, BudgetAdjustmentReason.TierAssigned, $"tier-{caseId}", RiskTier.Medium), Now, ct);
        Assert.Equal((40m, RiskTier.Medium), (raised.CapUsd, raised.Tier));
        Assert.Equal(raised, await budget.AdjustCaseBudgetAsync(
            new CaseBudgetAdjustment(tenant, caseId, 99m, BudgetAdjustmentReason.TierAssigned, $"tier-{caseId}", RiskTier.High), Now, ct));

        BudgetHold big = await budget.ReserveAsync(Reserve("r-3", 30m), ct);
        await budget.ReleaseAsync(big, Now, ct);
        Assert.Equal(0m, (await budget.GetCaseBudgetAsync(tenant, caseId, Now, ct)).ReservedUsd);

        BudgetHold stale = await budget.ReserveAsync(Reserve("r-4", 1m), ct);
        Assert.True(await budget.CommitStaleHoldsAsync(Now.AddMinutes(1), Now.AddMinutes(2), ct) >= 1);     // a global sweep: other tenants may have holds too
        Assert.Equal(1.045m, (await budget.GetCaseBudgetAsync(tenant, caseId, Now, ct)).SpentUsd);
        TenantDailySpend day = await budget.GetTenantDayAsync(tenant, DateOnly.FromDateTime(Now.UtcDateTime), ct);
        Assert.Equal(1.045m, day.CommittedUsd);
        Assert.Equal(stale.Day, day.Day);
    }

    /// <summary>Lanes P2 and P3 stop at 100% of the tenant budget; P0 and P1 continue to 110%.</summary>
    public static async Task TenantLanesAsync(IBudgetLedger budget, string tenant, CancellationToken ct)
    {
        for (int i = 0; i < 6; i++)
        {
            string caseId = $"AD-2026-1{i:D5}";
            await budget.AdjustCaseBudgetAsync(new CaseBudgetAdjustment(tenant, caseId, 1000m, BudgetAdjustmentReason.ExtensionApproved, $"x-{caseId}"), Now, ct);
            BudgetHold h = await budget.ReserveAsync(new BudgetReservation(tenant, caseId, "agent", $"{tenant}:lane-{i}", 25m, LlmLane.P2, Now), ct);
            await budget.CommitAsync(h, new UsageCost(0, 0, 0, 0, 0, 25m), Now, ct);
        }
        // 150 committed of a 150 daily budget.
        await Assert.ThrowsAsync<BudgetPausedException>(() =>
            budget.ReserveAsync(new BudgetReservation(tenant, "AD-2026-100000", "agent", $"{tenant}:lane-p2", 1m, LlmLane.P2, Now), ct));
        BudgetHold p1 = await budget.ReserveAsync(new BudgetReservation(tenant, "AD-2026-100000", "pr-narrator", $"{tenant}:lane-p1", 10m, LlmLane.P1, Now), ct);
        Assert.Equal(TenantBudgetState.AgentsPaused, (await budget.GetTenantDayAsync(tenant, p1.Day, ct)).State());
        await Assert.ThrowsAsync<BudgetPausedException>(() =>
            budget.ReserveAsync(new BudgetReservation(tenant, "AD-2026-100000", "pr-narrator", $"{tenant}:lane-p0", 10m, LlmLane.P0, Now), ct));
    }

    public static async Task KillSwitchesAsync(IKillSwitchStore store, string repo, CancellationToken ct)
    {
        var scope = new KillSwitchScope(KillSwitchScopeKind.Repo, repo);
        KillSwitchState engaged = await store.EngageAsync(new KillSwitchEngagement(PauseLevel.K2, scope, "phi_egressed", Now, "pc-1"), ct);
        Assert.Equal(engaged.Id, (await store.EngageAsync(new KillSwitchEngagement(PauseLevel.K2, scope, "again", Now), ct)).Id);
        await store.EngageAsync(new KillSwitchEngagement(PauseLevel.K1, new KillSwitchScope(KillSwitchScopeKind.Tenant, Samples.Tenant), "spend_anomaly", Now), ct);

        IReadOnlyList<KillSwitchState> active = await store.GetActiveAsync(ct);
        var request = new ControlStateRequest(Samples.Tenant, RepoId.Parse(repo));
        Assert.Equal(2, KillSwitchScopes.Applicable(active, request).Count(k => k.Scope == scope || k.Scope.Kind == KillSwitchScopeKind.Tenant));
        Assert.DoesNotContain(KillSwitchScopes.Applicable(active, request with { Repo = new RepoId("ssi", "other") }), k => k.Id == engaged.Id);

        Assert.True(await store.ReleaseAsync(engaged.Id, Now, "hash", ct));
        Assert.False(await store.ReleaseAsync(engaged.Id, Now, "hash", ct));
        Assert.DoesNotContain(await store.GetActiveAsync(ct), k => k.Id == engaged.Id);
    }

    /// <summary>Actor tokens live in their own column: cleared on dispatch and purged at expiry (migration 0002).</summary>
    public static async Task InboxActorTokensAsync(IInboxStore inbox, string prefix, CancellationToken ct)
    {
        var token = new InboxActorToken("eyJ.fake.token", Now.AddMinutes(5));
        InboxRow Row(string id) => new($"{prefix}:{id}", "slack", "restricted/inbox/1.json", new string('a', 64), Now, "{\"kind\":\"gate.decision\"}",
            Now.AddHours(25), ActorToken: token);

        Assert.True(await inbox.TryInsertAsync(Row("click1"), ct));
        Assert.True(await inbox.TryInsertAsync(Row("click2"), ct));
        Assert.Equal(token, (await inbox.GetAsync($"{prefix}:click1", ct))!.Row.ActorToken);
        Assert.Contains(await inbox.ClaimPendingAsync(100, TimeSpan.FromMinutes(1), Now, ct), e => e.Row.Key == $"{prefix}:click1" && e.Row.ActorToken == token);
        Assert.DoesNotContain("actor", (await inbox.GetAsync($"{prefix}:click1", ct))!.Row.RoutingJson, StringComparison.OrdinalIgnoreCase);

        await inbox.MarkDispatchedAsync($"{prefix}:click1", Samples.CaseId, Now, ct);
        Assert.Null((await inbox.GetAsync($"{prefix}:click1", ct))!.Row.ActorToken);

        await inbox.PurgeExpiredActorTokensAsync(Now.AddMinutes(4), ct);
        Assert.Equal(token, (await inbox.GetAsync($"{prefix}:click2", ct))!.Row.ActorToken);
        Assert.True(await inbox.PurgeExpiredActorTokensAsync(Now.AddMinutes(5), ct) >= 1);
        InboxEntry purged = (await inbox.GetAsync($"{prefix}:click2", ct))!;
        Assert.Null(purged.Row.ActorToken);
        Assert.Equal(InboxStatus.Pending, purged.Status);
    }

    /// <summary>A failed dispatch backs off until <c>notBefore</c> for every relay replica.</summary>
    public static async Task InboxBackoffAsync(IInboxStore inbox, string prefix, CancellationToken ct)
    {
        var row = new InboxRow($"{prefix}:Ev9", "slack", "restricted/inbox/9.json", new string('b', 64), Now, "{}", Now.AddHours(25));
        await inbox.TryInsertAsync(row, ct);
        Assert.Contains(await inbox.ClaimPendingAsync(100, TimeSpan.FromMinutes(1), Now, ct), e => e.Row.Key == row.Key);

        Assert.Equal(InboxStatus.Pending, await inbox.RecordFailureAsync(row.Key, "TemporalUnavailable", Now, Now.AddSeconds(30), ct));

        Assert.DoesNotContain(await inbox.ClaimPendingAsync(100, TimeSpan.FromMinutes(1), Now.AddSeconds(29), ct), e => e.Row.Key == row.Key);
        Assert.Contains(await inbox.ClaimPendingAsync(100, TimeSpan.FromMinutes(1), Now.AddSeconds(30), ct), e => e.Row.Key == row.Key);
        Assert.Equal(1, (await inbox.GetAsync(row.Key, ct))!.Attempts);
    }

    /// <summary>A reopen keyed by its inbox row allocates one case, even when the row is redelivered concurrently.</summary>
    public static async Task ReopenByInboxKeyAsync(ICaseThreadStore threads, string threadKey, string inboxPrefix, CancellationToken ct)
    {
        CaseThreadResult first = await threads.GetOrCreateAsync(threadKey, Samples.Tenant, Now, ct);

        CaseThread[] concurrent = await Task.WhenAll(Enumerable.Range(0, 4)
            .Select(_ => threads.ReopenAsync(threadKey, $"{inboxPrefix}:reopen1", Now.AddDays(1), ct)));
        CaseThread reopened = Assert.Single(concurrent.DistinctBy(t => t.CaseId));
        Assert.Equal(first.Thread.CaseId, reopened.ReopenOf);
        Assert.Equal(reopened.CaseId, (await threads.FindByThreadAsync(threadKey, ct))!.CaseId);

        CaseThread second = await threads.ReopenAsync(threadKey, $"{inboxPrefix}:reopen2", Now.AddDays(2), ct);
        Assert.Equal(reopened.CaseId, second.ReopenOf);
        Assert.Equal(reopened, await threads.ReopenAsync(threadKey, $"{inboxPrefix}:reopen1", Now.AddDays(3), ct));
        Assert.Equal(second.CaseId, (await threads.FindByThreadAsync(threadKey, ct))!.CaseId);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => threads.ReopenAsync($"{threadKey}-none", $"{inboxPrefix}:reopen3", Now, ct));
    }

    /// <summary>The read model finds a case by its PR (repo compared case-insensitively), newest update first, per tenant.</summary>
    public static async Task PrIndexAsync(ICaseReadModel readModel, string tenant, CancellationToken ct)
    {
        var repo = new RepoId("Your-Org", $"Timekeeping-{tenant}");
        int n = Random.Shared.Next(100_000, 999_000);                      // case IDs are global: unique per run in a shared database
        CaseStatus older = Samples.Status with { Tenant = tenant, CaseId = $"AD-2026-{n}", Pr = new PrRef(repo, 812) };
        CaseStatus newer = older with { CaseId = $"AD-2026-{n + 1}" };
        await readModel.UpsertAsync(older, Now, ct);
        await readModel.UpsertAsync(newer, Now.AddMinutes(1), ct);
        await readModel.UpsertAsync(older with { CaseId = $"AD-2026-{n + 2}", Pr = null }, Now.AddMinutes(2), ct);

        Assert.Equal(newer.CaseId, (await readModel.FindByPrAsync(tenant, new RepoId("ssi", $"timekeeping-{tenant}"), 812, ct))?.CaseId);
        Assert.Null(await readModel.FindByPrAsync(tenant, repo, 813, ct));
        Assert.Null(await readModel.FindByPrAsync($"{tenant}-other", repo, 812, ct));
    }

    /// <summary>One live assertion per person and pause command, shared by every portal replica.</summary>
    public static async Task ResumeAssertionsAsync(IResumeAssertionStore store, string commandId, CancellationToken ct)
    {
        ResumeAssertion Assertion(string oid, string token, int minute) => new(commandId, oid, token, Now.AddMinutes(minute + 5), Now.AddMinutes(minute));

        Assert.Equal(["apo-1"], (await store.AddAsync(Assertion("oid-apo", "apo-1", 0), Now, ct)).Select(a => a.Token));
        Assert.Equal(["apo-2"], (await store.AddAsync(Assertion("oid-apo", "apo-2", 1), Now.AddMinutes(1), ct)).Select(a => a.Token));
        IReadOnlyList<ResumeAssertion> both = await store.AddAsync(Assertion("oid-sec", "sec-1", 2), Now.AddMinutes(2), ct);
        Assert.Equal(["apo-2", "sec-1"], both.Select(a => a.Token));
        Assert.Equal(["sec-1"], (await store.GetAsync(commandId, Now.AddMinutes(6), ct)).Select(a => a.Token));

        await store.ClearAsync(commandId, ct);
        Assert.Empty(await store.GetAsync(commandId, Now, ct));
        await store.AddAsync(Assertion("oid-ops", "ops-1", 0), Now, ct);
        Assert.True(await store.PurgeExpiredAsync(Now.AddMinutes(5), ct) >= 1);
        Assert.Empty(await store.GetAsync(commandId, Now, ct));
    }

    /// <summary>What AutoDev posted is recorded once per event key and paged by sequence for the nightly sweep.</summary>
    public static async Task OutboundPostsAsync(IOutboundPostStore store, string tenant, CancellationToken ct)
    {
        OutboundPost Post(string key, OutboundTarget target, string location, int minute) =>
            new(tenant, Samples.CaseId, key, target, location, new string('e', 64), Now.AddMinutes(minute), target == OutboundTarget.PrBody ? Samples.Ref(ArtifactTypes.PrNarrative) : null);

        Assert.True(await store.RecordAsync(Post("card:1", OutboundTarget.ChatPost, "slack:T1/C1/1793715600.000100", 0), ct));
        Assert.False(await store.RecordAsync(Post("card:1", OutboundTarget.ChatPost, "slack:T1/C1/1793715600.000100", 0), ct));
        Assert.True(await store.RecordAsync(Post("pr-body:a1", OutboundTarget.PrBody, "github:ssi/timekeeping-api#812", 1), ct));
        Assert.True(await store.RecordAsync(Post("jira:pr", OutboundTarget.JiraWrite, "jira:TK-1042/comment/10001", 2), ct));
        Assert.True(await store.RecordAsync(Post("late", OutboundTarget.PrComment, "github:ssi/timekeeping-api#812/comment/7", 90), ct));

        IReadOnlyList<OutboundPostEntry> page1 = await store.ListAsync(tenant, Now, Now.AddHours(1), 0, 2, ct);
        Assert.Equal(["card:1", "pr-body:a1"], page1.Select(e => e.Post.EventKey));
        Assert.Equal(Post("pr-body:a1", OutboundTarget.PrBody, "github:ssi/timekeeping-api#812", 1), page1[1].Post);
        IReadOnlyList<OutboundPostEntry> page2 = await store.ListAsync(tenant, Now, Now.AddHours(1), page1[^1].Sequence, 2, ct);
        Assert.Equal(["jira:pr"], page2.Select(e => e.Post.EventKey));
        Assert.Empty(await store.ListAsync($"{tenant}-other", Now, Now.AddHours(1), 0, 10, ct));

        Assert.True(await store.PurgeBeforeAsync(Now.AddMinutes(60), ct) >= 3);
        Assert.Equal(["late"], (await store.ListAsync(tenant, Now, Now.AddHours(2), 0, 10, ct)).Select(e => e.Post.EventKey));
    }
}
