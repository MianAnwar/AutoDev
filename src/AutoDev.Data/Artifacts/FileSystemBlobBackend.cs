namespace AutoDev.Data.Artifacts;

/// <summary>
/// Local-disk <see cref="IBlobBackend"/> (Local mode with several processes sharing a folder). Writes go to a temporary
/// file and are moved into place without overwrite, so a blob appears whole or not at all.
/// </summary>
public sealed class FileSystemBlobBackend : IBlobBackend
{
    private readonly string _root;

    /// <summary>Uses <paramref name="root"/> as <c>{root}/{tenant}/{container}/{name}</c>.</summary>
    public FileSystemBlobBackend(string root)
    {
        _root = System.IO.Path.GetFullPath(root);
        Directory.CreateDirectory(_root);
    }

    /// <inheritdoc />
    public async Task<bool> TryCreateAsync(BlobLocation location, ReadOnlyMemory<byte> content, string contentType, IReadOnlyDictionary<string, string> metadata,
        CancellationToken cancellationToken = default)
    {
        string path = PathOf(location);
        if (File.Exists(path)) return false;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        await File.WriteAllBytesAsync(temp, content.ToArray(), cancellationToken);
        try
        {
            File.Move(temp, path, overwrite: false);
            return true;
        }
        catch (IOException) when (File.Exists(path))
        {
            File.Delete(temp);
            return false;
        }
    }

    /// <inheritdoc />
    public async Task<byte[]?> ReadAsync(BlobLocation location, CancellationToken cancellationToken = default)
    {
        string path = PathOf(location);
        return File.Exists(path) ? await File.ReadAllBytesAsync(path, cancellationToken) : null;
    }

    /// <inheritdoc />
    public Task LockAsync(BlobLocation location, DateTimeOffset until, CancellationToken cancellationToken = default)
    {
        File.SetAttributes(PathOf(location), FileAttributes.ReadOnly);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<bool> DeleteAsync(BlobLocation location, CancellationToken cancellationToken = default)
    {
        string path = PathOf(location);
        if (!File.Exists(path)) return Task.FromResult(false);
        File.SetAttributes(path, FileAttributes.Normal);
        File.Delete(path);
        return Task.FromResult(true);
    }

    private string PathOf(BlobLocation location)
    {
        string path = System.IO.Path.GetFullPath(System.IO.Path.Combine(_root, location.Tenant, location.Container, location.Name));
        if (!path.StartsWith(_root + System.IO.Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new ArgumentException("Blob name escapes the store root", nameof(location));
        return path;
    }
}
