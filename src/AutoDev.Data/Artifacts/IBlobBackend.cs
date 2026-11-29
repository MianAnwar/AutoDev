namespace AutoDev.Data.Artifacts;

/// <summary>Write-once blob primitives under <see cref="ArtifactStore"/>: Azure Blob in production, memory or disk locally.</summary>
public interface IBlobBackend
{
    /// <summary>Creates the blob if absent (If-None-Match: *); false when it already exists. Never overwrites.</summary>
    Task<bool> TryCreateAsync(BlobLocation location, ReadOnlyMemory<byte> content, string contentType, IReadOnlyDictionary<string, string> metadata,
        CancellationToken cancellationToken = default);

    /// <summary>The blob's bytes, or null when it does not exist.</summary>
    Task<byte[]?> ReadAsync(BlobLocation location, CancellationToken cancellationToken = default);

    /// <summary>Applies version-level immutability (WORM) until <paramref name="until"/>.</summary>
    Task LockAsync(BlobLocation location, DateTimeOffset until, CancellationToken cancellationToken = default);

    /// <summary>Deletes the blob (retention purge); false when it did not exist.</summary>
    Task<bool> DeleteAsync(BlobLocation location, CancellationToken cancellationToken = default);
}
