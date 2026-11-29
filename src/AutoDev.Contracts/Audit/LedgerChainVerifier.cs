namespace AutoDev.Contracts.Audit;

/// <summary>
/// Streams one tenant's chain through <see cref="LedgerHasher"/> entry by entry, so stores can verify millions of rows
/// page by page. Checks the tenant, seq continuity, the <c>prev_hash</c> link and each hash.
/// </summary>
public sealed class LedgerChainVerifier
{
    private readonly bool _fromGenesis;
    private string _prev;
    private long? _lastSeq;
    private string? _tenant;
    private long _count;
    private LedgerVerification? _failure;

    /// <summary>Starts at the genesis, or after an entry whose hash is <paramref name="prevHashBeforeFirst"/>.</summary>
    public LedgerChainVerifier(string? prevHashBeforeFirst = null)
    {
        _fromGenesis = prevHashBeforeFirst is null;
        _prev = prevHashBeforeFirst ?? LedgerHasher.GenesisHash;
    }

    /// <summary>Adds the next entry; returns false once the chain is broken.</summary>
    public bool Add(LedgerEntry entry)
    {
        if (_failure is not null) return false;
        _tenant ??= entry.Tenant;
        string? reason = entry.Tenant != _tenant ? "tenant_mismatch"
            : _lastSeq is { } last && entry.Seq != last + 1 ? "seq_gap"
            : _lastSeq is null && _fromGenesis && entry.Seq != 1 ? "seq_gap"
            : entry.PrevHash != _prev ? "prev_hash_mismatch"
            : LedgerHasher.ComputeHash(entry.PrevHash, LedgerHasher.CanonicalJson(entry)) != entry.Hash ? "hash_mismatch"
            : null;
        if (reason is not null)
        {
            _failure = new LedgerVerification(false, _count, entry.Seq, reason, _prev);
            return false;
        }
        _prev = entry.Hash;
        _lastSeq = entry.Seq;
        _count++;
        return true;
    }

    /// <summary>The result so far.</summary>
    public LedgerVerification Result() => _failure ?? new LedgerVerification(true, _count, null, null, _prev);
}
