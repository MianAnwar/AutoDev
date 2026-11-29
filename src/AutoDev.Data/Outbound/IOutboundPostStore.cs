namespace AutoDev.Data.Outbound;

/// <summary>What AutoDev posted where (spec Section 6.4), for <c>SweepOutboundPhi</c>. Metadata only.</summary>
public interface IOutboundPostStore
{
    /// <summary>Records a post; false when its event key is already recorded for the tenant (a retried side effect).</summary>
    Task<bool> RecordAsync(OutboundPost post, CancellationToken cancellationToken = default);

    /// <summary>
    /// Up to <paramref name="limit"/> posts of <paramref name="tenant"/> with <paramref name="from"/> &lt;= posted &lt;
    /// <paramref name="to"/> and a sequence above <paramref name="afterSequence"/>, in sequence order. Page by passing the
    /// last entry's sequence.
    /// </summary>
    Task<IReadOnlyList<OutboundPostEntry>> ListAsync(string tenant, DateTimeOffset from, DateTimeOffset to, long afterSequence, int limit,
        CancellationToken cancellationToken = default);

    /// <summary>Deletes the posts made before <paramref name="before"/> (all tenants); returns the count.</summary>
    Task<int> PurgeBeforeAsync(DateTimeOffset before, CancellationToken cancellationToken = default);
}
