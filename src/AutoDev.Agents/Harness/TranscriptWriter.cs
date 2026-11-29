using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Anthropic.Models.Messages;
using AutoDev.Contracts;
using AutoDev.Contracts.Artifacts;
using AutoDev.Data.Artifacts;

namespace AutoDev.Agents.Harness;

/// <summary>
/// The append-only transcript (spec Sections 5.1, 5.4 step 7 and 7.7): each turn appends a JSONL segment of the exact
/// message params sent (thinking signatures included) as a restricted <c>agent.transcript</c> artifact, chained by
/// hash. Resume reads the segments back, checks the chain and re-sends a byte-identical history.
/// </summary>
public sealed class TranscriptWriter(IArtifactStore store, ArtifactScope scope, ManifestProducer producer, TimeProvider time)
{
    private readonly List<ArtifactRef> _segments = [];

    /// <summary>Segments written so far, in order.</summary>
    public IReadOnlyList<ArtifactRef> Segments => _segments;

    /// <summary>The hash chain over every segment.</summary>
    public string Chain { get; private set; } = "";

    /// <summary>Messages written so far.</summary>
    public int MessageCount { get; private set; }

    /// <summary>Restores the writer from a checkpoint.</summary>
    public void Restore(IReadOnlyList<ArtifactRef> segments, string chain, int messageCount)
    {
        _segments.Clear();
        _segments.AddRange(segments);
        Chain = chain;
        MessageCount = messageCount;
    }

    /// <summary>Appends <paramref name="messages"/> as one segment for <paramref name="turn"/>.</summary>
    public async Task<ArtifactRef> AppendAsync(int turn, IReadOnlyList<MessageParam> messages, CancellationToken ct)
    {
        var text = new StringBuilder();
        foreach (MessageParam message in messages)
            text.Append("{\"turn\":").Append(turn).Append(",\"index\":").Append(MessageCount++).Append(",\"message\":").Append(JsonSerializer.Serialize(message)).Append("}\n");
        var write = new ArtifactWrite(scope, ArtifactTypes.AgentTranscript, producer, time.GetUtcNow());
        ArtifactRef segment = (await store.PutAsync(write, Encoding.UTF8.GetBytes(text.ToString()), ct)).Ref;
        _segments.Add(segment);
        Chain = Next(Chain, segment.Sha256);
        return segment;
    }

    /// <summary>Reads a checkpointed transcript; throws when the chain does not verify.</summary>
    public static async Task<List<MessageParam>> ReadAsync(IArtifactStore store, IReadOnlyList<ArtifactRef> segments, string expectedChain, CancellationToken ct)
    {
        string chain = "";
        var messages = new List<MessageParam>();
        foreach (ArtifactRef segment in segments)
        {
            chain = Next(chain, segment.Sha256);
            foreach (string line in Encoding.UTF8.GetString(await store.GetContentAsync(segment, ct)).Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                using JsonDocument document = JsonDocument.Parse(line);
                messages.Add(new MessageParam(document.RootElement.GetProperty("message").Clone()));
            }
        }
        if (chain != expectedChain) throw new InvalidDataException("Transcript hash chain does not match the checkpoint");
        return messages;
    }

    private static string Next(string chain, string segmentSha) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(chain + ":" + segmentSha)));
}
