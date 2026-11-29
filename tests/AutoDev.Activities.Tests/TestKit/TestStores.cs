using AutoDev.Activities.Integrations.Artifacts;
using AutoDev.Activities.Integrations.Control;
using AutoDev.Activities.Integrations.Ops;
using AutoDev.Contracts.Artifacts;
using AutoDev.Data;
using AutoDev.Data.Artifacts;
using AutoDev.Data.Budget;
using AutoDev.Data.Cases;
using AutoDev.Data.Idempotency;
using AutoDev.Data.Inbox;
using AutoDev.Data.KillSwitches;
using AutoDev.Data.Ledger;
using AutoDev.Data.Outbound;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace AutoDev.Activities.Tests.TestKit;

/// <summary>The AutoDev.Data in-memory stores wired together, with a fake clock.</summary>
internal sealed class TestStores
{
    public const string Tenant = "ssi-core";
    public const string CaseId = "AD-2026-004211";

    public TestStores()
    {
        Artifacts = new ArtifactStore(Blobs, Index, Options.Create(new ArtifactStoreOptions()));
        Writer = new ArtifactWriter(Artifacts, Time);
        Guardrails = new GuardrailService(Ledger, KillSwitches, Time);
        OutboundPosts = new OutboundPosts(Posts, Time);
        Transitions = new InMemoryCaseTransitionRecorder(Ledger, ReadModel, Outbox);
    }

    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 11, 3, 15, 0, 0, TimeSpan.Zero));
    public InMemoryBlobBackend Blobs { get; } = new();
    public InMemoryArtifactIndex Index { get; } = new();
    public ArtifactStore Artifacts { get; }
    public ArtifactWriter Writer { get; }
    public InMemoryLedgerStore Ledger { get; } = new();
    public InMemoryIdempotencyStore Idempotency { get; } = new();
    public InMemoryKillSwitchStore KillSwitches { get; } = new();
    public InMemoryCaseReadModel ReadModel { get; } = new();
    public InMemoryOutboxStore Outbox { get; } = new();
    public InMemoryBudgetLedger Budgets { get; } = new(Options.Create(new DataOptions()));
    public InMemoryOutboundPostStore Posts { get; } = new();
    public InMemoryCaseTransitionRecorder Transitions { get; }
    public GuardrailService Guardrails { get; }
    public OutboundPosts OutboundPosts { get; }

    public static ArtifactScope Scope(string phase = "00-intake", string attempt = "a1") =>
        new(Tenant, CaseId, new DateTimeOffset(2026, 11, 3, 14, 0, 0, TimeSpan.Zero), phase, attempt);
}
