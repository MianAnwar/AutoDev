using AutoDev.Contracts;

namespace AutoDev.Data.Checkpoints;

/// <summary>The latest checkpoint of an agent run (spec Section 5.4 step 8).</summary>
/// <param name="Turn">
/// The checkpoint sequence: it grows with every checkpoint the run writes (several per model turn, because the counters are
/// checkpointed before each tool call), so it orders checkpoints within an attempt but does not count model turns.
/// </param>
public sealed record CheckpointPointer(string AgentRunId, int Attempt, int Turn, ArtifactRef Checkpoint, DateTimeOffset UpdatedAt);
