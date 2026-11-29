using AutoDev.Contracts;
using AutoDev.Contracts.Artifacts;

namespace AutoDev.Data.Artifacts;

/// <summary>
/// Content-addressed, write-once artifact storage (spec Sections 6.1 to 6.4). The same content written again for the
/// same case, phase, attempt and type returns the existing artifact. Reads verify the sha256.
/// </summary>
public interface IArtifactStore
{
    /// <summary>Stores <paramref name="content"/> and returns its ref; WORM types are locked; PHI is refused outside <c>restricted</c>.</summary>
    Task<StoredArtifact> PutAsync(ArtifactWrite write, ReadOnlyMemory<byte> content, CancellationToken cancellationToken = default);

    /// <summary>The content of <paramref name="artifact"/>; throws <see cref="ArtifactHashMismatchException"/> when it does not verify.</summary>
    Task<byte[]> GetContentAsync(ArtifactRef artifact, CancellationToken cancellationToken = default);

    /// <summary>The manifest of <paramref name="artifactId"/>, or null.</summary>
    Task<ArtifactManifest?> GetManifestAsync(string artifactId, CancellationToken cancellationToken = default);

    /// <summary>Marks artifacts superseded by a re-run (never overwrites them).</summary>
    Task<int> MarkSupersededAsync(IReadOnlyList<string> artifactIds, string supersededBy, CancellationToken cancellationToken = default);

    /// <summary>Deletes up to <paramref name="limit"/> expired artifacts of a tenant (WORM and legal holds kept until their date).</summary>
    Task<int> PurgeExpiredAsync(string tenant, DateOnly asOf, int limit, CancellationToken cancellationToken = default);
}
