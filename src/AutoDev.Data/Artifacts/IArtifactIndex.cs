using AutoDev.Contracts.Artifacts;

namespace AutoDev.Data.Artifacts;

/// <summary>
/// The artifact index and manifest mirror (spec Section 6.1: <c>case.manifest</c> is also mirrored to PostgreSQL).
/// The content key (tenant, case, phase folder, attempt, type, sha256) is unique, which makes writes idempotent.
/// </summary>
public interface IArtifactIndex
{
    /// <summary>Adds <paramref name="entry"/>, or returns the entry that already holds its content key.</summary>
    Task<ArtifactIndexEntry> AddOrGetAsync(ArtifactIndexEntry entry, CancellationToken cancellationToken = default);

    /// <summary>The entry of <paramref name="artifactId"/>.</summary>
    Task<ArtifactIndexEntry?> FindAsync(string artifactId, CancellationToken cancellationToken = default);

    /// <summary>The entry holding this content key.</summary>
    Task<ArtifactIndexEntry?> FindByContentAsync(ArtifactScope scope, string type, string sha256, CancellationToken cancellationToken = default);

    /// <summary>Sets <c>supersededBy</c>; returns how many entries changed.</summary>
    Task<int> MarkSupersededAsync(IReadOnlyList<string> artifactIds, string supersededBy, CancellationToken cancellationToken = default);

    /// <summary>Entries of a tenant whose retention ended before <paramref name="asOf"/> and that are not under legal hold.</summary>
    Task<IReadOnlyList<ArtifactIndexEntry>> ListExpiredAsync(string tenant, DateOnly asOf, int limit, CancellationToken cancellationToken = default);

    /// <summary>Removes an entry after its blob was purged.</summary>
    Task RemoveAsync(string artifactId, CancellationToken cancellationToken = default);
}
