using AutoDev.Contracts.Audit;

namespace AutoDev.Data.Ledger;

/// <summary>
/// The append-only, hash-chained audit ledger (spec Section 8.8). One chain per tenant, written by a single writer that
/// holds a per-tenant advisory lock, assigns <c>seq</c> inside the locked transaction and inserts in batches, so
/// concurrent writers cannot fork the chain. Appends are idempotent by event key.
/// </summary>
public interface ILedgerStore
{
    /// <summary>Appends events in order (any mix of tenants); an existing event key returns its receipt with <c>AlreadyRecorded</c>.</summary>
    Task<IReadOnlyList<LedgerReceipt>> AppendAsync(IReadOnlyList<LedgerEventInput> events, CancellationToken cancellationToken = default);

    /// <summary>Entries of one tenant chain from <paramref name="fromSeq"/>, in seq order.</summary>
    Task<IReadOnlyList<LedgerEntry>> ReadAsync(string tenant, long fromSeq, int limit, CancellationToken cancellationToken = default);

    /// <summary>The entries of one case, in seq order.</summary>
    Task<IReadOnlyList<LedgerEntry>> ReadCaseAsync(string tenant, string caseId, CancellationToken cancellationToken = default);

    /// <summary>The chain head.</summary>
    Task<LedgerHead> GetHeadAsync(string tenant, CancellationToken cancellationToken = default);

    /// <summary>Recomputes the whole chain (the daily job; any failure pages).</summary>
    Task<LedgerVerification> VerifyAsync(string tenant, CancellationToken cancellationToken = default);

    /// <summary>Records an anchor written to WORM storage.</summary>
    Task RecordAnchorAsync(LedgerAnchor anchor, CancellationToken cancellationToken = default);

    /// <summary>The latest anchor of the tenant chain.</summary>
    Task<LedgerAnchor?> GetLastAnchorAsync(string tenant, CancellationToken cancellationToken = default);
}
