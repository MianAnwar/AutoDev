using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Audit;
using AutoDev.Data.Cases;
using AutoDev.Data.Inbox;

namespace AutoDev.Data.Ledger;

/// <summary>In-memory <see cref="ICaseTransitionRecorder"/> over the in-memory stores (no transaction).</summary>
public sealed class InMemoryCaseTransitionRecorder(ILedgerStore ledger, ICaseReadModel readModel, IOutboxStore outbox) : ICaseTransitionRecorder
{
    /// <inheritdoc />
    public async Task<LedgerReceipt> RecordAsync(CaseTransitionRecord record, CancellationToken cancellationToken = default)
    {
        LedgerReceipt receipt = await ledger.AppendAsync(CaseTransitions.ToLedgerEvent(record), cancellationToken);
        if (receipt.AlreadyRecorded) return receipt;
        await readModel.UpsertAsync(record.Status, record.At, cancellationToken);
        await outbox.EnqueueAsync(IOutboxStore.CaseTransitionsTopic, record.CaseId, CaseTransitions.ToOutboxJson(record), record.At, cancellationToken);
        return receipt;
    }
}
