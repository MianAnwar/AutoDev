namespace AutoDev.Data.Checkpoints;

/// <summary>In-memory <see cref="ICheckpointStore"/>.</summary>
public sealed class InMemoryCheckpointStore : ICheckpointStore
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, CheckpointPointer> _latest = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public Task<bool> TryAdvanceAsync(CheckpointPointer pointer, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_latest.TryGetValue(pointer.AgentRunId, out CheckpointPointer? current)
                && (current.Attempt, current.Turn).CompareTo((pointer.Attempt, pointer.Turn)) >= 0)
            {
                return Task.FromResult(false);
            }
            _latest[pointer.AgentRunId] = pointer;
            return Task.FromResult(true);
        }
    }

    /// <inheritdoc />
    public Task<CheckpointPointer?> GetLatestAsync(string agentRunId, CancellationToken cancellationToken = default)
    {
        lock (_gate) return Task.FromResult(_latest.GetValueOrDefault(agentRunId));
    }
}
