namespace AutoDev.Data.KillSwitches;

/// <summary>In-memory <see cref="IResumeAssertionStore"/> (Local mode: one portal process).</summary>
public sealed class InMemoryResumeAssertionStore : IResumeAssertionStore
{
    private readonly Lock _gate = new();
    private readonly Dictionary<(string CommandId, string ActorOid), ResumeAssertion> _assertions = [];

    /// <inheritdoc />
    public Task<IReadOnlyList<ResumeAssertion>> AddAsync(ResumeAssertion assertion, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            _assertions[(assertion.CommandId, assertion.ActorOid)] = assertion;
            foreach (var key in _assertions.Where(a => a.Key.CommandId == assertion.CommandId && a.Value.ExpiresAt <= now).Select(a => a.Key).ToList())
                _assertions.Remove(key);
            return Task.FromResult(Live(assertion.CommandId, now));
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ResumeAssertion>> GetAsync(string commandId, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        lock (_gate) return Task.FromResult(Live(commandId, now));
    }

    /// <inheritdoc />
    public Task ClearAsync(string commandId, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            foreach (var key in _assertions.Keys.Where(k => k.CommandId == commandId).ToList()) _assertions.Remove(key);
        }
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<int> PurgeExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            var expired = _assertions.Where(a => a.Value.ExpiresAt <= now).Select(a => a.Key).ToList();
            foreach (var key in expired) _assertions.Remove(key);
            return Task.FromResult(expired.Count);
        }
    }

    private IReadOnlyList<ResumeAssertion> Live(string commandId, DateTimeOffset now) =>
        _assertions.Values.Where(a => a.CommandId == commandId && a.ExpiresAt > now).OrderBy(a => a.CreatedAt).ThenBy(a => a.ActorOid, StringComparer.Ordinal).ToList();
}
