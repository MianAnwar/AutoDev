namespace AutoDev.Data.Outbound;

/// <summary>In-memory <see cref="IOutboundPostStore"/>.</summary>
public sealed class InMemoryOutboundPostStore : IOutboundPostStore
{
    private readonly Lock _gate = new();
    private readonly List<OutboundPostEntry> _posts = [];
    private readonly HashSet<(string Tenant, string EventKey)> _keys = [];
    private long _sequence;

    /// <inheritdoc />
    public Task<bool> RecordAsync(OutboundPost post, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (!_keys.Add((post.Tenant, post.EventKey))) return Task.FromResult(false);
            _posts.Add(new OutboundPostEntry(++_sequence, post));
            return Task.FromResult(true);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<OutboundPostEntry>> ListAsync(string tenant, DateTimeOffset from, DateTimeOffset to, long afterSequence, int limit,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<OutboundPostEntry>>(_posts
                .Where(e => e.Post.Tenant == tenant && e.Post.PostedAt >= from && e.Post.PostedAt < to && e.Sequence > afterSequence)
                .Take(limit).ToList());
        }
    }

    /// <inheritdoc />
    public Task<int> PurgeBeforeAsync(DateTimeOffset before, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            var old = _posts.Where(e => e.Post.PostedAt < before).ToList();
            foreach (OutboundPostEntry entry in old)
            {
                _posts.Remove(entry);
                _keys.Remove((entry.Post.Tenant, entry.Post.EventKey));
            }
            return Task.FromResult(old.Count);
        }
    }
}
