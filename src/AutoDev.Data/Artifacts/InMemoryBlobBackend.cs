using System.Collections.Concurrent;

namespace AutoDev.Data.Artifacts;

/// <summary>In-memory <see cref="IBlobBackend"/> for Local mode and tests.</summary>
public sealed class InMemoryBlobBackend : IBlobBackend
{
    private readonly ConcurrentDictionary<BlobLocation, (byte[] Content, DateTimeOffset? LockedUntil)> _blobs = new();

    /// <inheritdoc />
    public Task<bool> TryCreateAsync(BlobLocation location, ReadOnlyMemory<byte> content, string contentType, IReadOnlyDictionary<string, string> metadata,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(_blobs.TryAdd(location, (content.ToArray(), null)));

    /// <inheritdoc />
    public Task<byte[]?> ReadAsync(BlobLocation location, CancellationToken cancellationToken = default) =>
        Task.FromResult(_blobs.TryGetValue(location, out var blob) ? blob.Content.ToArray() : null);

    /// <inheritdoc />
    public Task LockAsync(BlobLocation location, DateTimeOffset until, CancellationToken cancellationToken = default)
    {
        _blobs.AddOrUpdate(location, _ => throw new KeyNotFoundException(location.Path()), (_, blob) => (blob.Content, until));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<bool> DeleteAsync(BlobLocation location, CancellationToken cancellationToken = default) => Task.FromResult(_blobs.TryRemove(location, out _));

}
