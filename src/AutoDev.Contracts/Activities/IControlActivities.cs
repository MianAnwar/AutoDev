using AutoDev.Contracts.Security;
using AutoDev.Contracts.Catalog;
using Temporalio.Activities;

namespace AutoDev.Contracts.Activities;

/// <summary>
/// External control inputs enter workflows only through activities (spec Section 4.9): kill-switch state and policy
/// version (re-checked after waking, Section 4.6), trusted keys, the case budget ledger and automatic guardrail trips.
/// </summary>
[ActivityInterface(TaskQueues.Integrations, ImplementingGroups.Integrations)]
public interface IControlActivities
{
    /// <summary>Kill switches in scope, policy version, config snapshot, LLM breaker and tenant budget state.</summary>
    [Activity(ActivityNames.GetControlState)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Integrations), "read-only")]
    Task<ControlState> GetControlStateAsync(ControlStateRequest request);

    /// <summary>The public keys trusted for actor tokens, envelopes, lease signals and pause commands.</summary>
    [Activity(ActivityNames.GetTrustedKeys)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Integrations), "read-only")]
    Task<TrustedKeys> GetTrustedKeysAsync(TrustedKeysRequest request);

    /// <summary>The case's cap, spend and open reservations.</summary>
    [Activity(ActivityNames.GetCaseBudget)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Integrations), "read-only")]
    Task<CaseBudget> GetCaseBudgetAsync(CaseBudgetRequest request);

    /// <summary>Sets the cap from the tier, or applies an approved BudgetExtension.</summary>
    [Activity(ActivityNames.AdjustCaseBudget)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Integrations), "event key; re-applying the same adjustment is a no-op")]
    Task<CaseBudget> AdjustCaseBudgetAsync(CaseBudgetAdjustment adjustment);

    /// <summary>Counts a guardrail event toward automatic kill-switch trips.</summary>
    [Activity(ActivityNames.RecordGuardrailEvent)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Integrations), "event key counted once")]
    Task<GuardrailVerdict> RecordGuardrailEventAsync(GuardrailEventRequest request);
}
