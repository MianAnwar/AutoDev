using System.Security.Cryptography;
using AutoDev.Contracts;
using AutoDev.Contracts.Artifacts;
using AutoDev.Data.Artifacts;

namespace AutoDev.Activities.Integrations.Ingest;

/// <summary>
/// Reads the raw body that ingress wrote to <c>restricted</c> (spec Sections 3.1 and 9.4) and checks it against the inbox
/// row's <c>bodySha256</c>. <c>blobRef</c> is the logical path <c>autodev-artifacts-{tenant}/restricted/{name}</c>
/// (<see cref="BlobLocation.Path"/>).
/// </summary>
public sealed class RawBodyReader(IBlobBackend blobs)
{
    /// <summary>The verified raw bytes; throws <see cref="ArtifactHashMismatchException"/> when the hash differs.</summary>
    public async Task<byte[]> ReadAsync(string tenant, InboxRef inbox, CancellationToken cancellationToken = default)
    {
        BlobLocation location = Parse(tenant, inbox.BlobRef);
        byte[] body = await blobs.ReadAsync(location, cancellationToken) ?? throw new KeyNotFoundException("Raw body not found");
        if (!string.Equals(Convert.ToHexStringLower(SHA256.HashData(body)), inbox.BodySha256, StringComparison.OrdinalIgnoreCase))
            throw new ArtifactHashMismatchException(inbox.InboxId);
        return body;
    }

    /// <summary>Parses a blob ref; it must name the tenant's <c>restricted</c> container.</summary>
    public static BlobLocation Parse(string tenant, string blobRef)
    {
        string prefix = $"{ArtifactPaths.LogicalRoot(tenant)}/restricted/";
        if (!blobRef.StartsWith(prefix, StringComparison.Ordinal) || blobRef.Length == prefix.Length || blobRef.Contains("..", StringComparison.Ordinal))
            throw new FormatException("blobRef must point into the tenant's restricted container");
        return new BlobLocation(tenant, "restricted", blobRef[prefix.Length..]);
    }
}
