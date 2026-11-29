namespace AutoDev.Data.Inbox;

/// <summary>In-memory <see cref="IInboxStore"/> for Local mode and tests.</summary>
public sealed class InMemoryInboxStore : IInboxStore
{
    private readonly Lock _gate = new();
    // LeasedUntil is the relay lease; NotBefore is the shared back-off after a failed dispatch.
    private readonly Dictionary<string, (InboxEntry Entry, DateTimeOffset? LeasedUntil, DateTimeOffset? NotBefore)> _rows = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public Task<bool> TryInsertAsync(InboxRow row, CancellationToken cancellationToken = default)
    {
        lock (_gate) return Task.FromResult(_rows.TryAdd(row.Key, (new InboxEntry(row, InboxStatus.Pending, 0, null, null, null), null, null)));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<InboxEntry>> ClaimPendingAsync(int max, TimeSpan leaseFor, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            var claimed = _rows.Values
                .Where(r => r.Entry.Status == InboxStatus.Pending && (r.LeasedUntil is null || r.LeasedUntil <= now) && (r.NotBefore is null || r.NotBefore <= now))
                .OrderBy(r => r.Entry.Row.ReceivedAt)
                .Take(max)
                .Select(r => r.Entry)
                .ToList();
            foreach (InboxEntry entry in claimed) _rows[entry.Row.Key] = (entry, now + leaseFor, null);
            return Task.FromResult<IReadOnlyList<InboxEntry>>(claimed);
        }
    }

    /// <inheritdoc />
    public Task MarkDispatchedAsync(string key, string caseId, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_rows.TryGetValue(key, out var row))
            {
                InboxEntry dispatched = row.Entry with { Row = row.Entry.Row with { ActorToken = null }, Status = InboxStatus.Dispatched, CaseId = caseId, DispatchedAt = now };
                _rows[key] = (dispatched, null, null);
            }
        }
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<InboxStatus> RecordFailureAsync(string key, string errorCode, DateTimeOffset now, CancellationToken cancellationToken = default) =>
        RecordFailureAsync(key, errorCode, now, now, cancellationToken);

    /// <inheritdoc />
    public Task<InboxStatus> RecordFailureAsync(string key, string errorCode, DateTimeOffset now, DateTimeOffset notBefore, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (!_rows.TryGetValue(key, out var row)) throw new KeyNotFoundException($"No inbox row {key}");
            int attempts = row.Entry.Attempts + 1;
            InboxStatus status = attempts >= IInboxStore.MaxDispatchAttempts ? InboxStatus.Parked : InboxStatus.Pending;
            _rows[key] = (row.Entry with { Attempts = attempts, LastErrorCode = errorCode, Status = status }, null, notBefore);
            return Task.FromResult(status);
        }
    }

    /// <inheritdoc />
    public Task<int> PurgeExpiredActorTokensAsync(DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            var expired = _rows.Where(r => r.Value.Entry.Row.ActorToken is { } token && token.ExpiresAt <= now).ToList();
            foreach (var (key, row) in expired)
                _rows[key] = row with { Entry = row.Entry with { Row = row.Entry.Row with { ActorToken = null } } };
            return Task.FromResult(expired.Count);
        }
    }

    /// <inheritdoc />
    public Task<InboxEntry?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        lock (_gate) return Task.FromResult(_rows.TryGetValue(key, out var row) ? row.Entry : null);
    }

    /// <inheritdoc />
    public Task<int> PurgeExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            var expired = _rows.Where(r => r.Value.Entry.Row.ExpiresAt <= now).Select(r => r.Key).ToList();
            foreach (string key in expired) _rows.Remove(key);
            return Task.FromResult(expired.Count);
        }
    }
}
