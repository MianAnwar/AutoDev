using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Audit;

namespace AutoDev.Data.Ledger;

/// <summary>
/// Backs the <c>RecordCaseTransition</c> activity: appends the ledger event, upserts the case read model and enqueues the
/// analytics outbox row, in one transaction where the store supports it.
/// </summary>
public interface ICaseTransitionRecorder
{
    /// <summary>Records <paramref name="record"/>; idempotent by its event key.</summary>
    Task<LedgerReceipt> RecordAsync(CaseTransitionRecord record, CancellationToken cancellationToken = default);
}
