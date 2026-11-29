using AutoDev.Contracts.Audit;
using AutoDev.Contracts.Catalog;
using Temporalio.Activities;

namespace AutoDev.Contracts.Activities;

/// <summary>Batch work of the operations workflows (spec Section 4.2): sweeper, PHI sweep, retention, probes, outcome watch.</summary>
[ActivityInterface(TaskQueues.Integrations, ImplementingGroups.Integrations)]
public interface IOpsActivities
{
    /// <summary>Stalls, notification debt and overdue parked cases (visibility query).</summary>
    [Activity(ActivityNames.FindCasesNeedingAttention)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.OpsBatch), "read-only")]
    Task<SweepResult> FindCasesNeedingAttentionAsync(SweepRequest request);

    /// <summary>Re-scans everything AutoDev posted; a hit is <c>phi.egressed</c> (incident, P1, K2).</summary>
    [Activity(ActivityNames.SweepOutboundPhi)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.OpsBatch), "(tenant, window) scanned idempotently; incidents keyed by message")]
    Task<PhiSweepResult> SweepOutboundPhiAsync(PhiSweepRequest request);

    /// <summary>Purges expired artifacts and blob versions (WORM and legal holds kept) and lists orphan branches.</summary>
    [Activity(ActivityNames.ApplyRetention)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.OpsBatch), "deleting a deleted blob is a no-op")]
    Task<RetentionReport> ApplyRetentionAsync(RetentionRequest request);

    /// <summary>Posts the canned probe and waits for the card (10 s).</summary>
    [Activity(ActivityNames.RunSyntheticProbe)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.OpsBatch), "probe ID; probe rows carry synthetic=true")]
    Task<ProbeResult> RunSyntheticProbeAsync(ProbeRequest request);

    /// <summary>Anchors the tenant chain head to the WORM <c>ledger-anchors</c> container (hourly, Section 8.8).</summary>
    [Activity(ActivityNames.AnchorLedger)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.ArtifactIo), "one anchor blob per tenant and hour; write-once")]
    Task<LedgerAnchorResult> AnchorLedgerAsync(LedgerAnchorRequest request);

    /// <summary>Recomputes the tenant chain (daily, Section 8.8); any failure pages.</summary>
    [Activity(ActivityNames.VerifyLedgerChain)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.OpsBatch), "read-only")]
    Task<LedgerVerification> VerifyLedgerChainAsync(LedgerVerifyRequest request);

    /// <summary>14-day revert watch; writes <c>outcome.metrics</c>.</summary>
    [Activity(ActivityNames.CollectOutcomeMetrics)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.OpsBatch), "(tenant, day)")]
    Task<OutcomeSweepResult> CollectOutcomeMetricsAsync(OutcomeSweepRequest request);
}
