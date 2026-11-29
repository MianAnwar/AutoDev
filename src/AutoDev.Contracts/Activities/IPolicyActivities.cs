using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Catalog;
using Temporalio.Activities;

namespace AutoDev.Contracts.Activities;

/// <summary>
/// Policy evaluation over versioned YAML in <c>autodev-policy</c> (spec Sections 2.3 rows 9 and 21, 4.6, 8.3, 8.4).
/// Deterministic; deny by default; the policy version is stamped on every decision.
/// </summary>
[ActivityInterface(TaskQueues.Integrations, ImplementingGroups.Model)]
public interface IPolicyActivities
{
    /// <summary>Routing, eligibility and autonomy (<c>policy.routing</c>).</summary>
    [Activity(ActivityNames.EvaluateRoutingPolicy)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Integrations), "deterministic for (brief, policy version)")]
    Task<RoutingDecision> EvaluateRoutingPolicyAsync(RoutingPolicyRequest request);

    /// <summary>Risk tier, approvers, step-up, caps (<c>plan.risk</c>); also over the actual changeset in verification.</summary>
    [Activity(ActivityNames.EvaluateRiskPolicy)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Integrations), "deterministic for (target, policy version)")]
    Task<RiskDecision> EvaluateRiskPolicyAsync(RiskPolicyRequest request);

    /// <summary>CODEOWNERS of the scoped paths intersected with <c>grp-autodev-approvers-&lt;team&gt;</c>.</summary>
    [Activity(ActivityNames.SnapshotEligibleApprovers)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Integrations), "read-only snapshot")]
    Task<ApproverSnapshot> SnapshotEligibleApproversAsync(ApproverSnapshotRequest request);

    /// <summary>Snapshots everything a gate validates against: approvers, roles, ladder, calendar, expiry, trusted keys.</summary>
    [Activity(ActivityNames.SnapshotGateSpec)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Integrations), "read-only snapshot; nonce supplied by the workflow")]
    Task<GateSpec> SnapshotGateSpecAsync(GateSpecRequest request);
}
