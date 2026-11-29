using System.Security.Cryptography;
using AutoDev.Contracts;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Model;
using Microsoft.Extensions.Options;

namespace AutoDev.Data.Artifacts;

/// <summary>
/// The <see cref="IArtifactStore"/>: layout from spec Section 6.2 over an <see cref="IBlobBackend"/>, with the
/// <see cref="IArtifactIndex"/> as the source of truth for IDs and manifests.
/// </summary>
public sealed class ArtifactStore(IBlobBackend blobs, IArtifactIndex index, IOptions<ArtifactStoreOptions> options) : IArtifactStore
{
    /// <inheritdoc />
    public async Task<StoredArtifact> PutAsync(ArtifactWrite write, ReadOnlyMemory<byte> content, CancellationToken cancellationToken = default)
    {
        ArtifactTypeInfo info = ArtifactTypes.Info(write.Type);
        if (write.Phi && info.Container != ArtifactContainer.Restricted)
            throw new InvalidOperationException($"PHI may only be stored in restricted artifacts, not {write.Type}");

        string sha256 = Convert.ToHexStringLower(SHA256.HashData(content.Span));
        if (await index.FindByContentAsync(write.Scope, write.Type, sha256, cancellationToken) is { } existing)
            return new StoredArtifact(existing.Manifest.ToRef(), existing.Manifest, existing.Location, true);

        string artifactId = Identifiers.ArtifactId(write.CreatedAt, Guid.NewGuid());
        BlobLocation location = LocationOf(write.Scope, info, sha256, artifactId);
        ArtifactManifest manifest = BuildManifest(write, info, artifactId, sha256, content.Length);
        var metadata = new Dictionary<string, string>
        {
            ["artifactId"] = artifactId, ["sha256"] = sha256, ["type"] = write.Type, ["caseId"] = write.Scope.CaseId,
        };
        if (!await blobs.TryCreateAsync(location, content, info.MediaType, metadata, cancellationToken))
        {
            // Clean paths are content-addressed, so an existing blob holds the same bytes, except the attempt manifest.
            byte[]? stored = await blobs.ReadAsync(location, cancellationToken);
            if (stored is null || Convert.ToHexStringLower(SHA256.HashData(stored)) != sha256) throw new ArtifactConflictException(location.Path());
        }
        if (info.Worm) await blobs.LockAsync(location, manifest.Retention.Until.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), cancellationToken);

        ArtifactIndexEntry entry = await index.AddOrGetAsync(
            new ArtifactIndexEntry(manifest, location, write.Scope.Phase, write.Scope.AttemptLabel, info.Worm), cancellationToken);
        return new StoredArtifact(entry.Manifest.ToRef(), entry.Manifest, entry.Location, entry.Manifest.ArtifactId != artifactId);
    }

    /// <inheritdoc />
    public async Task<byte[]> GetContentAsync(ArtifactRef artifact, CancellationToken cancellationToken = default)
    {
        ArtifactIndexEntry entry = await index.FindAsync(artifact.Id, cancellationToken) ?? throw new KeyNotFoundException($"Unknown artifact {artifact.Id}");
        byte[] content = await blobs.ReadAsync(entry.Location, cancellationToken) ?? throw new ArtifactHashMismatchException(artifact.Id);
        string actual = Convert.ToHexStringLower(SHA256.HashData(content));
        if (actual != artifact.Sha256 || actual != entry.Manifest.Sha256) throw new ArtifactHashMismatchException(artifact.Id);
        return content;
    }

    /// <inheritdoc />
    public async Task<ArtifactManifest?> GetManifestAsync(string artifactId, CancellationToken cancellationToken = default) =>
        (await index.FindAsync(artifactId, cancellationToken))?.Manifest;

    /// <inheritdoc />
    public Task<int> MarkSupersededAsync(IReadOnlyList<string> artifactIds, string supersededBy, CancellationToken cancellationToken = default) =>
        index.MarkSupersededAsync(artifactIds, supersededBy, cancellationToken);

    /// <inheritdoc />
    public async Task<int> PurgeExpiredAsync(string tenant, DateOnly asOf, int limit, CancellationToken cancellationToken = default)
    {
        int purged = 0;
        foreach (ArtifactIndexEntry entry in await index.ListExpiredAsync(tenant, asOf, limit, cancellationToken))
        {
            await blobs.DeleteAsync(entry.Location, cancellationToken);
            await index.RemoveAsync(entry.Manifest.ArtifactId, cancellationToken);
            purged++;
        }
        return purged;
    }

    private BlobLocation LocationOf(ArtifactScope scope, ArtifactTypeInfo info, string sha256, string artifactId)
    {
        string env = options.Value.Environment;
        return info.Container switch
        {
            ArtifactContainer.Restricted => new BlobLocation(scope.Tenant, "restricted", ArtifactPaths.RestrictedBlob(env, scope, info.Type, artifactId)),
            _ when info.Type == ArtifactTypes.CaseManifest => new BlobLocation(scope.Tenant, "clean", ArtifactPaths.AttemptManifest(env, scope)),
            _ => new BlobLocation(scope.Tenant, "clean", ArtifactPaths.CleanBlob(env, scope, info.Type, sha256)),
        };
    }

    private ArtifactManifest BuildManifest(ArtifactWrite write, ArtifactTypeInfo info, string artifactId, string sha256, long bytes)
    {
        string container = info.Container == ArtifactContainer.Restricted ? "restricted" : "clean";
        ManifestEncryption? encryption = options.Value.EncryptionKeyIds.TryGetValue(container, out string? keyId) ? new ManifestEncryption(keyId) : null;
        return new ArtifactManifest(
            artifactId, sha256, write.Type, write.SchemaVersion, info.MediaType, bytes, write.Scope.CaseId, write.Scope.Tenant,
            ManifestPhase(write.Scope.Phase), AttemptNumber(write.Scope.AttemptLabel), write.WorkflowId, write.RunId, write.Producer,
            (write.Inputs ?? []).Select(ManifestInput.From).ToList(),
            new ManifestClassification(write.DataClass, write.Phi, write.Redaction, write.Trust ?? info.Trust),
            write.Usage, new ManifestRetention(info.Retention, info.Retention.Until(write.CreatedAt), false), encryption, write.TraceId, null, write.CreatedAt);
    }

    // "40-implement" -> "implement" (the manifest's phase, as in the Section 6.3 example).
    private static string ManifestPhase(string storagePhase) => storagePhase.Length > 3 && storagePhase[2] == '-' ? storagePhase[3..] : storagePhase;

    // "a2", "v1" or "a2.r1" -> 2, 1, 2.
    private static int AttemptNumber(string attemptLabel)
    {
        ReadOnlySpan<char> digits = attemptLabel.AsSpan(1);
        int dot = digits.IndexOf('.');
        return int.TryParse(dot < 0 ? digits : digits[..dot], out int n) ? n : 0;
    }
}
