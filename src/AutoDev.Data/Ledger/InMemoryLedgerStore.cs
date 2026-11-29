using AutoDev.Contracts.Audit;

namespace AutoDev.Data.Ledger;

/// <summary>In-memory <see cref="ILedgerStore"/> with the same chain rules (one lock plays the per-tenant advisory lock).</summary>
public sealed class InMemoryLedgerStore : ILedgerStore
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, List<LedgerEntry>> _chains = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<LedgerAnchor>> _anchors = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public Task<IReadOnlyList<LedgerReceipt>> AppendAsync(IReadOnlyList<LedgerEventInput> events, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            var receipts = new List<LedgerReceipt>(events.Count);
            foreach (LedgerEventInput input in events)
            {
                List<LedgerEntry> chain = Chain(input.Tenant);
                LedgerEntry? existing = chain.FirstOrDefault(e => e.EventKey == input.EventKey);
                if (existing is not null)
                {
                    receipts.Add(new LedgerReceipt(existing.Seq, existing.Hash, true));
                    continue;
                }
                LedgerEntry last = chain.LastOrDefault() ?? Genesis(input.Tenant);
                LedgerEntry sealedEntry = LedgerHasher.Seal(last.Seq + 1, last.Hash, input);
                chain.Add(sealedEntry);
                receipts.Add(new LedgerReceipt(sealedEntry.Seq, sealedEntry.Hash, false));
            }
            return Task.FromResult<IReadOnlyList<LedgerReceipt>>(receipts);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<LedgerEntry>> ReadAsync(string tenant, long fromSeq, int limit, CancellationToken cancellationToken = default)
    {
        lock (_gate) return Task.FromResult<IReadOnlyList<LedgerEntry>>(Chain(tenant).Where(e => e.Seq >= fromSeq).Take(limit).ToList());
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<LedgerEntry>> ReadCaseAsync(string tenant, string caseId, CancellationToken cancellationToken = default)
    {
        lock (_gate) return Task.FromResult<IReadOnlyList<LedgerEntry>>(Chain(tenant).Where(e => e.CaseId == caseId).ToList());
    }

    /// <inheritdoc />
    public Task<LedgerHead> GetHeadAsync(string tenant, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            LedgerEntry? last = Chain(tenant).LastOrDefault();
            return Task.FromResult(new LedgerHead(tenant, last?.Seq ?? 0, last?.Hash ?? LedgerHasher.GenesisHash));
        }
    }

    /// <inheritdoc />
    public Task<LedgerVerification> VerifyAsync(string tenant, CancellationToken cancellationToken = default)
    {
        lock (_gate) return Task.FromResult(LedgerHasher.Verify(Chain(tenant).ToList()));
    }

    /// <inheritdoc />
    public Task RecordAnchorAsync(LedgerAnchor anchor, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (!_anchors.TryGetValue(anchor.Tenant, out List<LedgerAnchor>? list)) _anchors[anchor.Tenant] = list = [];
            if (list.All(a => a.Seq != anchor.Seq)) list.Add(anchor);
        }
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<LedgerAnchor?> GetLastAnchorAsync(string tenant, CancellationToken cancellationToken = default)
    {
        lock (_gate) return Task.FromResult(_anchors.TryGetValue(tenant, out var list) ? list.MaxBy(a => a.Seq) : null);
    }

    private List<LedgerEntry> Chain(string tenant)
    {
        if (!_chains.TryGetValue(tenant, out List<LedgerEntry>? chain)) _chains[tenant] = chain = [];
        return chain;
    }

    private static LedgerEntry Genesis(string tenant) =>
        new(0, tenant, null, default, default, "", "", null, null, null, null, null, "", default, "", LedgerHasher.GenesisHash);
}
