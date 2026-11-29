namespace AutoDev.Data.Checkpoints;

/// <summary>
/// Checkpoint pointers written If-Match on <c>(agentRunId, attempt, turn)</c> (spec Sections 5.4 and 10.6): a write
/// succeeds only when its (attempt, turn) is newer than the stored one, so a stale attempt never overwrites a newer checkpoint.
/// </summary>
public interface ICheckpointStore
{
    /// <summary>Stores <paramref name="pointer"/> if it is newer; false when a newer or equal checkpoint exists.</summary>
    Task<bool> TryAdvanceAsync(CheckpointPointer pointer, CancellationToken cancellationToken = default);

    /// <summary>The latest checkpoint of the run.</summary>
    Task<CheckpointPointer?> GetLatestAsync(string agentRunId, CancellationToken cancellationToken = default);
}
