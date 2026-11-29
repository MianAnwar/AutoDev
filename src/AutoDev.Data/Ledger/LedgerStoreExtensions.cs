using AutoDev.Contracts.Audit;

namespace AutoDev.Data.Ledger;

/// <summary>Convenience over <see cref="ILedgerStore"/>.</summary>
public static class LedgerStoreExtensions
{
    /// <summary>Appends one event.</summary>
    public static async Task<LedgerReceipt> AppendAsync(this ILedgerStore store, LedgerEventInput input, CancellationToken cancellationToken = default) =>
        (await store.AppendAsync([input], cancellationToken))[0];
}
