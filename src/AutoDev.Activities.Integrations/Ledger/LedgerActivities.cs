using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Audit;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Data.Ledger;

namespace AutoDev.Activities.Integrations.Ledger;

/// <summary>
/// Audit ledger appends (spec Section 8.8): one hash chain per tenant through <see cref="ILedgerStore"/>, idempotent by
/// event key. Case transitions go through <see cref="ICaseTransitionRecorder"/>, which writes the ledger event, the read
/// model and the analytics outbox together.
/// </summary>
public sealed class LedgerActivities(ILedgerStore ledger, ICaseTransitionRecorder transitions, TimeProvider time) : ILedgerActivities
{
    /// <inheritdoc />
    public Task<LedgerReceipt> AppendLedgerEventAsync(LedgerEventInput input) => ledger.AppendAsync(input, ActivityFailures.Token);

    /// <inheritdoc />
    public Task<LedgerReceipt> RecordGateReassignedAsync(GateSpec spec)
    {
        // Who is eligible is recorded as a hash of the sorted object IDs; the IDs themselves are in the gate snapshot.
        string eligible = LedgerHasher.Sha256Hex(string.Join('\n', spec.Eligible.Keys.Order(StringComparer.Ordinal)));
        var input = new LedgerEventInput(spec.Tenant, spec.CaseId, $"gate:{spec.GateId}:reassigned:{spec.Nonce}", ActorKind.System, "autodev-orchestrator",
            "gate.reassigned", spec.GateId, eligible, spec.PolicyVersion.Length > 0 ? spec.PolicyVersion : null, null, null, time.GetUtcNow());
        return ledger.AppendAsync(input, ActivityFailures.Token);
    }

    /// <inheritdoc />
    public Task<LedgerReceipt> RecordCaseTransitionAsync(CaseTransitionRecord record) => transitions.RecordAsync(record, ActivityFailures.Token);
}
