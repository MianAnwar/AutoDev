using AutoDev.Contracts;

namespace AutoDev.Data.Cases;

/// <summary>In-memory <see cref="ICaseThreadStore"/>.</summary>
public sealed class InMemoryCaseThreadStore : ICaseThreadStore
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, CaseThread> _byCase = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _currentByThread = new(StringComparer.Ordinal);
    private readonly Dictionary<int, long> _sequences = [];
    private readonly Dictionary<string, string> _reopenedByInbox = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public Task<CaseThreadResult> GetOrCreateAsync(string threadKey, string tenant, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_currentByThread.TryGetValue(threadKey, out string? existing)) return Task.FromResult(new CaseThreadResult(_byCase[existing], false));
            return Task.FromResult(new CaseThreadResult(Allocate(threadKey, tenant, now, null), true));
        }
    }

    /// <inheritdoc />
    public Task<CaseThread?> FindByThreadAsync(string threadKey, CancellationToken cancellationToken = default)
    {
        lock (_gate) return Task.FromResult(_currentByThread.TryGetValue(threadKey, out string? caseId) ? _byCase[caseId] : null);
    }

    /// <inheritdoc />
    public Task<CaseThread?> FindByCaseAsync(string caseId, CancellationToken cancellationToken = default)
    {
        lock (_gate) return Task.FromResult(_byCase.GetValueOrDefault(caseId));
    }

    /// <inheritdoc />
    public Task<CaseThread> ReopenAsync(string threadKey, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (!_currentByThread.TryGetValue(threadKey, out string? current)) throw new KeyNotFoundException("The thread has no case to reopen");
            return Task.FromResult(Allocate(threadKey, _byCase[current].Tenant, now, current));
        }
    }

    /// <inheritdoc />
    public Task<CaseThread> ReopenAsync(string threadKey, string inboxKey, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_reopenedByInbox.TryGetValue(inboxKey, out string? reopened)) return Task.FromResult(_byCase[reopened]);
            if (!_currentByThread.TryGetValue(threadKey, out string? current)) throw new KeyNotFoundException("The thread has no case to reopen");
            CaseThread thread = Allocate(threadKey, _byCase[current].Tenant, now, current);
            _reopenedByInbox[inboxKey] = thread.CaseId;
            return Task.FromResult(thread);
        }
    }

    private CaseThread Allocate(string threadKey, string tenant, DateTimeOffset now, string? reopenOf)
    {
        int year = now.UtcDateTime.Year;
        long next = _sequences.GetValueOrDefault(year) + 1;
        _sequences[year] = next;
        var thread = new CaseThread(Identifiers.CaseId(year, next), threadKey, tenant, now, reopenOf);
        _byCase[thread.CaseId] = thread;
        _currentByThread[threadKey] = thread.CaseId;
        return thread;
    }
}
