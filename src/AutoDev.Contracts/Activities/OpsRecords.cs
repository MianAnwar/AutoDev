using System.Text.Json.Serialization;
using AutoDev.Contracts.Model;

// Request and response records of IOpsActivities, used by the operations workflows (spec Section 4.2).
namespace AutoDev.Contracts.Activities;

/// <summary>Input of <c>FindCasesNeedingAttention</c> (visibility query on <c>State</c>, <c>StateEnteredAt</c>, <c>NotificationDebt</c>).</summary>
public sealed record SweepRequest(DateTimeOffset Now, TimeSpan StallAfter, TimeSpan ParkedEscalateAfter);

/// <summary>What the sweeper found.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SweepFinding>))]
public enum SweepFinding
{
    Stalled,
    NotificationDebt,
    ParkedOverdue,
}

/// <summary>One case to nudge.</summary>
public sealed record SweepItem(string WorkflowId, string CaseId, SweepFinding Finding, CaseStateName State, DateTimeOffset StateEnteredAt);

/// <summary>Result of <c>FindCasesNeedingAttention</c>.</summary>
public sealed record SweepResult(IReadOnlyList<SweepItem> Items);

/// <summary>Input of <c>SweepOutboundPhi</c>: re-scan everything AutoDev posted in the window.</summary>
public sealed record PhiSweepRequest(string Tenant, DateTimeOffset From, DateTimeOffset To);

/// <summary>Result of <c>SweepOutboundPhi</c>. A hit is <c>phi.egressed</c>: incident, P1 page and automatic K2.</summary>
public sealed record PhiSweepResult(int Scanned, int Hits, IReadOnlyList<string> CaseIds, bool KillSwitchTripped);

/// <summary>Input of <c>ApplyRetention</c> (Section 6.4).</summary>
public sealed record RetentionRequest(string Tenant, DateTimeOffset Now, bool DryRun);

/// <summary>Result of <c>ApplyRetention</c>: WORM items and legal holds are kept; branch lists go to owners for approval.</summary>
public sealed record RetentionReport(int ArtifactsPurged, int VersionsPurged, int KeptForHoldOrWorm, IReadOnlyList<string> OrphanBranches, IReadOnlyList<string> StaleBranches);

/// <summary>Input of <c>RunSyntheticProbe</c>: a canned request (with SQL and script fragments) in an allowlisted probe channel.</summary>
public sealed record ProbeRequest(ChatPlatform Platform, string ProbeId, DateTimeOffset At);

/// <summary>Result of <c>RunSyntheticProbe</c>; the card must appear within 10 s.</summary>
public sealed record ProbeResult(bool Posted, string? CaseId, TimeSpan? CardLatency);

/// <summary>Input of <c>CollectOutcomeMetrics</c>: the 14-day revert watch.</summary>
public sealed record OutcomeSweepRequest(string Tenant, DateTimeOffset Now, int WindowDays = 14);

/// <summary>Result of <c>CollectOutcomeMetrics</c> (<c>outcome.metrics</c>).</summary>
public sealed record OutcomeSweepResult(int CasesChecked, int Reverts, ArtifactRef? MetricsRef = null);

/// <summary>Input of <c>AnchorLedger</c>.</summary>
public sealed record LedgerAnchorRequest(string Tenant, DateTimeOffset Hour);

/// <summary>Result of <c>AnchorLedger</c>; not anchored when the chain is empty, unchanged, or this hour is done.</summary>
public sealed record LedgerAnchorResult(bool Anchored, long Seq, string? Hash);

/// <summary>Input of <c>VerifyLedgerChain</c>.</summary>
public sealed record LedgerVerifyRequest(string Tenant);
