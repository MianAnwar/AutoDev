using AutoDev.Contracts.Activities;

namespace AutoDev.Data.KillSwitches;

/// <summary>In-memory <see cref="IKillSwitchStore"/>.</summary>
public sealed class InMemoryKillSwitchStore : IKillSwitchStore
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, KillSwitchState> _active = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public Task<KillSwitchState> EngageAsync(KillSwitchEngagement engagement, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            KillSwitchState? existing = _active.Values.FirstOrDefault(k => k.Level == engagement.Level && k.Scope == engagement.Scope);
            if (existing is not null) return Task.FromResult(existing);
            var state = new KillSwitchState($"ks_{Guid.NewGuid():N}", engagement.Level, engagement.Scope, engagement.ReasonCode, engagement.Now, engagement.CommandId);
            _active[state.Id] = state;
            return Task.FromResult(state);
        }
    }

    /// <inheritdoc />
    public Task<bool> ReleaseAsync(string id, DateTimeOffset now, string? releasedByHash = null, CancellationToken cancellationToken = default)
    {
        lock (_gate) return Task.FromResult(_active.Remove(id));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<KillSwitchState>> GetActiveAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate) return Task.FromResult<IReadOnlyList<KillSwitchState>>(_active.Values.OrderBy(k => k.EngagedAt).ToList());
    }
}
