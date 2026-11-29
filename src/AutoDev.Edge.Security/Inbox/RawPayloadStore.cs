using System.Globalization;
using AutoDev.Contracts.Artifacts;
using AutoDev.Data;
using AutoDev.Data.Artifacts;
using Microsoft.Extensions.Options;

namespace AutoDev.Edge.Security.Inbox;

/// <summary>Stores raw inbound bodies in <c>restricted</c> before their inbox row exists (spec Sections 3.1 and 9.4).</summary>
public interface IRawPayloadStore
{
    /// <summary>Writes <paramref name="body"/> (content-addressed, write-once) and returns its blob reference.</summary>
    Task<string> PutAsync(string tenant, string source, ReadOnlyMemory<byte> body, string sha256, string contentType, DateTimeOffset receivedAt,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// <see cref="IRawPayloadStore"/> over the blob backend: <c>restricted/{env}/inbox/{source}/{yyyy}/{MM}/{dd}/{sha256}.raw</c>.
/// The body has no case yet, so it cannot use the case folder of Section 6.2; <c>StoreRawMessage</c> copies it into the
/// case later. Envelope encryption with the restricted CMK is a property of the container (AutoDev.Data).
/// TODO(spec §9.4): the inbox prefix needs the same 30-day retention rule as raw case artifacts (RetentionWorkflow, G2).
/// </summary>
public sealed class BlobRawPayloadStore(IBlobBackend blobs, IOptions<ArtifactStoreOptions> artifacts) : IRawPayloadStore
{
    /// <summary>The container that alone may hold raw chat bodies.</summary>
    public const string RestrictedContainer = "restricted";

    /// <inheritdoc />
    public async Task<string> PutAsync(string tenant, string source, ReadOnlyMemory<byte> body, string sha256, string contentType,
        DateTimeOffset receivedAt, CancellationToken cancellationToken = default)
    {
        DateTimeOffset utc = receivedAt.ToUniversalTime();
        string name = string.Create(CultureInfo.InvariantCulture, $"{artifacts.Value.Environment}/inbox/{source}/{utc:yyyy}/{utc:MM}/{utc:dd}/{sha256}.raw");
        var location = new BlobLocation(tenant, RestrictedContainer, name);
        var metadata = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["dataClass"] = DataClasses.RawChat,
            ["source"] = source,
            ["sha256"] = sha256,
        };
        // Write-once: false means the same bytes were already stored, which is the same reference.
        await blobs.TryCreateAsync(location, body, contentType, metadata, cancellationToken).ConfigureAwait(false);
        return location.Path();
    }
}
