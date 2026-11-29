using System.Collections.Concurrent;
using Azure;
using Azure.Core;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Options;

namespace AutoDev.Data.Artifacts;

/// <summary>
/// Azure Blob <see cref="IBlobBackend"/> (spec Sections 3.1, 6.2 and 6.4). Authenticates with Azure.Identity (workload
/// identity), never account keys. Writes use If-None-Match: * so artifacts are write-once; WORM types get a
/// version-level immutability policy (locked in production). Containers carry their own CMK (encryption scopes are
/// configured on the account, not here).
/// </summary>
public sealed class AzureBlobBackend(IOptions<ArtifactStoreOptions> options, TokenCredential credential) : IBlobBackend
{
    private readonly ConcurrentDictionary<Uri, BlobServiceClient> _services = new();

    /// <inheritdoc />
    public async Task<bool> TryCreateAsync(BlobLocation location, ReadOnlyMemory<byte> content, string contentType, IReadOnlyDictionary<string, string> metadata,
        CancellationToken cancellationToken = default)
    {
        var upload = new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = contentType },
            Metadata = metadata.ToDictionary(m => m.Key, m => m.Value),
            Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All },
        };
        try
        {
            await Blob(location).UploadAsync(BinaryData.FromBytes(content), upload, cancellationToken);
            return true;
        }
        catch (RequestFailedException e) when (e.Status is 409 or 412)
        {
            return false;
        }
    }

    /// <inheritdoc />
    public async Task<byte[]?> ReadAsync(BlobLocation location, CancellationToken cancellationToken = default)
    {
        try
        {
            Response<BlobDownloadResult> result = await Blob(location).DownloadContentAsync(cancellationToken);
            return result.Value.Content.ToArray();
        }
        catch (RequestFailedException e) when (e.Status == 404)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public Task LockAsync(BlobLocation location, DateTimeOffset until, CancellationToken cancellationToken = default)
    {
        var policy = new BlobImmutabilityPolicy
        {
            ExpiresOn = until,
            PolicyMode = options.Value.LockWormPolicies ? BlobImmutabilityPolicyMode.Locked : BlobImmutabilityPolicyMode.Unlocked,
        };
        return Blob(location).SetImmutabilityPolicyAsync(policy, cancellationToken: cancellationToken);
    }

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(BlobLocation location, CancellationToken cancellationToken = default)
    {
        // TODO(spec §6.4): RetentionWorkflow also purges prior blob versions and soft-deleted blobs of expired artifacts.
        Response<bool> deleted = await Blob(location).DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: cancellationToken);
        return deleted.Value;
    }

    private BlobClient Blob(BlobLocation location)
    {
        ArtifactStoreOptions o = options.Value;
        Uri account = location.Container == Contracts.Artifacts.ArtifactPaths.LedgerAnchorContainer && o.LedgerAnchorAccount is { } anchors
            ? anchors
            : o.Accounts.TryGetValue(location.Tenant, out Uri? tenantAccount)
                ? tenantAccount
                : throw new InvalidOperationException($"No artifact storage account configured for tenant {location.Tenant}");
        BlobServiceClient service = _services.GetOrAdd(account, uri => new BlobServiceClient(uri, credential));
        return service.GetBlobContainerClient(location.Container).GetBlobClient(location.Name);
    }
}
