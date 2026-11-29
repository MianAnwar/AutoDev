using System.Text;
using System.Text.Json;
using AutoDev.Contracts;
using AutoDev.Contracts.Artifacts;
using AutoDev.Data.Artifacts;

namespace AutoDev.Activities.Integrations.Artifacts;

/// <summary>
/// Writes integration-produced artifacts through <see cref="IArtifactStore"/> (spec Sections 6.1 to 6.3) with the
/// activity as producer. JSON bodies use <see cref="ArtifactJson.Options"/> (camelCase) so equal content hashes equally.
/// </summary>
public sealed class ArtifactWriter(IArtifactStore store, TimeProvider time)
{
    /// <summary>The producer version recorded in manifests.</summary>
    public const string ProducerVersion = "1.0.0";

    /// <summary>Serializes <paramref name="body"/> and stores it.</summary>
    public Task<ArtifactRef> PutJsonAsync<T>(ArtifactScope scope, string type, string producer, T body, IReadOnlyList<ArtifactRef>? inputs = null,
        string dataClass = DataClasses.Internal, bool phi = false, string redaction = "n/a", CancellationToken cancellationToken = default) =>
        PutAsync(scope, type, producer, JsonSerializer.SerializeToUtf8Bytes(body, ArtifactJson.Options), inputs, dataClass, phi, redaction, cancellationToken);

    /// <summary>Stores UTF-8 text.</summary>
    public Task<ArtifactRef> PutTextAsync(ArtifactScope scope, string type, string producer, string text, IReadOnlyList<ArtifactRef>? inputs = null,
        string dataClass = DataClasses.Internal, bool phi = false, string redaction = "n/a", CancellationToken cancellationToken = default) =>
        PutAsync(scope, type, producer, Encoding.UTF8.GetBytes(text), inputs, dataClass, phi, redaction, cancellationToken);

    /// <summary>Stores raw bytes.</summary>
    public async Task<ArtifactRef> PutAsync(ArtifactScope scope, string type, string producer, byte[] content, IReadOnlyList<ArtifactRef>? inputs = null,
        string dataClass = DataClasses.Internal, bool phi = false, string redaction = "n/a", CancellationToken cancellationToken = default)
    {
        var write = new ArtifactWrite(scope, type, new ManifestProducer("activity", producer, ProducerVersion), time.GetUtcNow(), inputs,
            DataClass: dataClass, Phi: phi, Redaction: redaction);
        StoredArtifact stored = await store.PutAsync(write, content, cancellationToken).ConfigureAwait(false);
        return stored.Ref;
    }

    /// <summary>Reads an artifact as UTF-8 text.</summary>
    public async Task<string> ReadTextAsync(ArtifactRef artifact, CancellationToken cancellationToken = default) =>
        Encoding.UTF8.GetString(await store.GetContentAsync(artifact, cancellationToken).ConfigureAwait(false));

    /// <summary>Reads an artifact as a JSON document (caller disposes).</summary>
    public async Task<JsonDocument> ReadJsonAsync(ArtifactRef artifact, CancellationToken cancellationToken = default) =>
        JsonDocument.Parse(await store.GetContentAsync(artifact, cancellationToken).ConfigureAwait(false));
}
