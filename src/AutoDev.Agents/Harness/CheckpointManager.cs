using System.Text.Json;
using AutoDev.Contracts;
using AutoDev.Contracts.Artifacts;
using AutoDev.Data.Artifacts;
using AutoDev.Data.Checkpoints;

namespace AutoDev.Agents.Harness;

/// <summary>
/// Writes checkpoints as <c>agent.checkpoint</c> artifacts and advances the pointer If-Match on
/// <c>(agentRunId, attempt, turn)</c> (spec Sections 5.4 and 10.4): a stale attempt can never overwrite a newer one,
/// and learns that it is stale. The pointer's turn position is the checkpoint's sequence in the run: the turn count,
/// moved on by one for each extra checkpoint inside a turn (the counters persisted before a long execute, finding
/// HYG-8), so it only ever grows. A save identical to the previous one writes nothing.
/// </summary>
public sealed class CheckpointManager(IArtifactStore store, ICheckpointStore pointers, TimeProvider time)
{
    private int _sequence;
    private (int Attempt, ArtifactRef Ref, byte[] Body)? _last;

    /// <summary>The latest checkpoint of a run, or null.</summary>
    public async Task<(CheckpointDocument Document, ArtifactRef Ref)?> LoadAsync(string agentRunId, CancellationToken ct)
    {
        CheckpointPointer? pointer = await pointers.GetLatestAsync(agentRunId, ct);
        if (pointer is null) return null;
        CheckpointDocument document = JsonSerializer.Deserialize<CheckpointDocument>(await store.GetContentAsync(pointer.Checkpoint, ct), ArtifactJson.Options)
            ?? throw new InvalidDataException("Empty checkpoint");
        _sequence = Math.Max(_sequence, pointer.Turn);
        return (document, pointer.Checkpoint);
    }

    /// <summary>Saves <paramref name="document"/>; throws <see cref="StaleAttemptException"/> when a newer checkpoint exists.</summary>
    public async Task<ArtifactRef> SaveAsync(ArtifactScope scope, ManifestProducer producer, CheckpointDocument document, CancellationToken ct)
    {
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(document, ArtifactJson.Options);
        if (_last is { } last && last.Attempt == document.Attempt && body.AsSpan().SequenceEqual(last.Body)) return last.Ref;
        int sequence = Math.Max(_sequence + 1, document.Turn);
        var write = new ArtifactWrite(scope, ArtifactTypes.AgentCheckpoint, producer, time.GetUtcNow(), document.TranscriptSegments);
        ArtifactRef stored = (await store.PutAsync(write, body, ct)).Ref;
        bool advanced = await pointers.TryAdvanceAsync(new CheckpointPointer(document.AgentRunId, document.Attempt, sequence, stored, time.GetUtcNow()), ct);
        if (!advanced) throw new StaleAttemptException("checkpoint");
        _sequence = sequence;
        _last = (document.Attempt, stored, body);
        return stored;
    }

    /// <summary>A deep copy of <paramref name="document"/> (its harness state objects are mutable).</summary>
    public static CheckpointDocument Copy(CheckpointDocument document) =>
        JsonSerializer.Deserialize<CheckpointDocument>(JsonSerializer.SerializeToUtf8Bytes(document, ArtifactJson.Options), ArtifactJson.Options)!;
}
