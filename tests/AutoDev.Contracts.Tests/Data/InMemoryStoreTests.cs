using AutoDev.Data;
using AutoDev.Data.Budget;
using AutoDev.Data.Cases;
using AutoDev.Data.Checkpoints;
using AutoDev.Data.Idempotency;
using AutoDev.Data.Inbox;
using AutoDev.Data.KillSwitches;
using AutoDev.Data.Ledger;
using AutoDev.Data.Outbound;
using Microsoft.Extensions.Options;

namespace AutoDev.Contracts.Tests.Data;

/// <summary>The in-memory stores (Local mode) hold the same contract as PostgreSQL.</summary>
public sealed class InMemoryStoreTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public Task Inbox() => StoreScenarios.InboxAsync(new InMemoryInboxStore(), "slack:T1", Ct);

    [Fact]
    public Task Case_threads() => StoreScenarios.CaseThreadsAsync(new InMemoryCaseThreadStore(), "slack:T1/C1/1.0", Ct);

    [Fact]
    public Task Idempotency_keys() => StoreScenarios.IdempotencyAsync(new InMemoryIdempotencyStore(), "AD-2026-004211:plan:a1:solution-planner:abc", Ct);

    [Fact]
    public Task Checkpoints() => StoreScenarios.CheckpointsAsync(new InMemoryCheckpointStore(), "ar_1", Ct);

    [Fact]
    public Task Ledger() => StoreScenarios.LedgerAsync(new InMemoryLedgerStore(), "ssi-core", Ct);

    [Fact]
    public Task Case_transitions()
    {
        var ledger = new InMemoryLedgerStore();
        var readModel = new InMemoryCaseReadModel();
        var outbox = new InMemoryOutboxStore();
        return StoreScenarios.TransitionsAsync(new InMemoryCaseTransitionRecorder(ledger, readModel, outbox), readModel, outbox, ledger, "ssi-core", "AD-2026-004211", Ct);
    }

    [Fact]
    public Task Budget() => StoreScenarios.BudgetAsync(new InMemoryBudgetLedger(Options.Create(new DataOptions())), "ssi-core", "AD-2026-004211", Ct);

    [Fact]
    public Task Tenant_budget_lanes() => StoreScenarios.TenantLanesAsync(new InMemoryBudgetLedger(Options.Create(new DataOptions())), "ssi-secondary", Ct);

    [Fact]
    public Task Kill_switches() => StoreScenarios.KillSwitchesAsync(new InMemoryKillSwitchStore(), "ssi/timekeeping-api", Ct);

    [Fact]
    public Task Inbox_actor_tokens() => StoreScenarios.InboxActorTokensAsync(new InMemoryInboxStore(), "slack:T1", Ct);

    [Fact]
    public Task Inbox_backoff() => StoreScenarios.InboxBackoffAsync(new InMemoryInboxStore(), "slack:T1", Ct);

    [Fact]
    public Task Reopen_by_inbox_key() => StoreScenarios.ReopenByInboxKeyAsync(new InMemoryCaseThreadStore(), "slack:T1/C1/2.0", "slack:T1", Ct);

    [Fact]
    public Task Read_model_pr_index() => StoreScenarios.PrIndexAsync(new InMemoryCaseReadModel(), "ssi-core", Ct);

    [Fact]
    public Task Resume_assertions() => StoreScenarios.ResumeAssertionsAsync(new InMemoryResumeAssertionStore(), "pc-1", Ct);

    [Fact]
    public Task Outbound_posts() => StoreScenarios.OutboundPostsAsync(new InMemoryOutboundPostStore(), "ssi-core", Ct);
}
