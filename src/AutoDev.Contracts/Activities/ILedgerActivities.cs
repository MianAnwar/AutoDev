using AutoDev.Contracts.Audit;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Catalog;
using Temporalio.Activities;

namespace AutoDev.Contracts.Activities;

/// <summary>Audit ledger appends (spec Section 8.8): one hash chain per tenant, written by a single <c>LedgerWriter</c>.</summary>
[ActivityInterface(TaskQueues.Integrations, ImplementingGroups.Integrations)]
public interface ILedgerActivities
{
    /// <summary>Appends one event.</summary>
    [Activity(ActivityNames.AppendLedgerEvent)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.ArtifactIo), "event key unique per tenant chain")]
    Task<LedgerReceipt> AppendLedgerEventAsync(LedgerEventInput input);

    /// <summary>Records a gate reassignment (named CODEOWNERS added, new nonce) (spec Section 11.3 sample).</summary>
    [Activity(ActivityNames.RecordGateReassigned)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Integrations), "event key gate:{gateId}:reassigned:{nonce}")]
    Task<LedgerReceipt> RecordGateReassignedAsync(GateSpec spec);

    /// <summary>Records a state transition: ledger event, case read model and analytics outbox in one transaction.</summary>
    [Activity(ActivityNames.RecordCaseTransition)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.ArtifactIo), "event key unique per tenant chain")]
    Task<LedgerReceipt> RecordCaseTransitionAsync(CaseTransitionRecord record);
}
