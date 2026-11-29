using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Audit;
using AutoDev.Data.Cases;
using AutoDev.Data.Inbox;
using Npgsql;

namespace AutoDev.Data.Ledger;

/// <summary>PostgreSQL <see cref="ICaseTransitionRecorder"/>: ledger, read model and outbox in one transaction.</summary>
public sealed class NpgsqlCaseTransitionRecorder(NpgsqlDataSource dataSource) : ICaseTransitionRecorder
{
    /// <inheritdoc />
    public async Task<LedgerReceipt> RecordAsync(CaseTransitionRecord record, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        LedgerReceipt receipt = (await NpgsqlLedgerStore.AppendAsync(connection, transaction, [CaseTransitions.ToLedgerEvent(record)], cancellationToken))[0];
        if (!receipt.AlreadyRecorded)
        {
            await NpgsqlCaseReadModel.UpsertAsync(connection, transaction, record.Status, record.At, cancellationToken);
            await NpgsqlOutboxStore.EnqueueAsync(connection, transaction, IOutboxStore.CaseTransitionsTopic, record.CaseId,
                CaseTransitions.ToOutboxJson(record), record.At, cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        return receipt;
    }
}
