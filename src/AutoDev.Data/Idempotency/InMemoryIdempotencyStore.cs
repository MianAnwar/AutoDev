namespace AutoDev.Data.Idempotency;

/// <summary>In-memory <see cref="IIdempotencyStore"/>.</summary>
public sealed class InMemoryIdempotencyStore : IIdempotencyStore
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, (string Value, DateTimeOffset ExpiresAt)> _keys = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public Task<string?> TryGetAsync(string key, CancellationToken cancellationToken = default)
    {
        lock (_gate) return Task.FromResult(_keys.TryGetValue(key, out var entry) ? entry.Value : null);
    }

    /// <inheritdoc />
    public Task<IdempotencyClaim> PutIfAbsentAsync(string key, string scope, string valueJson, DateTimeOffset now, DateTimeOffset expiresAt,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_keys.TryGetValue(key, out var existing)) return Task.FromResult(new IdempotencyClaim(false, existing.Value));
            _keys[key] = (valueJson, expiresAt);
            return Task.FromResult(new IdempotencyClaim(true, valueJson));
        }
    }

    /// <inheritdoc />
    public Task<int> PurgeExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            var expired = _keys.Where(k => k.Value.ExpiresAt <= now).Select(k => k.Key).ToList();
            foreach (string key in expired) _keys.Remove(key);
            return Task.FromResult(expired.Count);
        }
    }
}
