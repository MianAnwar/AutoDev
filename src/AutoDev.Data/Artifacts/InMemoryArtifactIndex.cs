using AutoDev.Contracts.Artifacts;

namespace AutoDev.Data.Artifacts;

/// <summary>In-memory <see cref="IArtifactIndex"/>.</summary>
public sealed class InMemoryArtifactIndex : IArtifactIndex
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, ArtifactIndexEntry> _byId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _byContent = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public Task<ArtifactIndexEntry> AddOrGetAsync(ArtifactIndexEntry entry, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            string key = ContentKey(entry.Manifest.Tenant, entry.Manifest.CaseId, entry.StoragePhase, entry.AttemptLabel, entry.Manifest.Type, entry.Manifest.Sha256);
            if (_byContent.TryGetValue(key, out string? id)) return Task.FromResult(_byId[id]);
            _byContent[key] = entry.Manifest.ArtifactId;
            _byId[entry.Manifest.ArtifactId] = entry;
            return Task.FromResult(entry);
        }
    }

    /// <inheritdoc />
    public Task<ArtifactIndexEntry?> FindAsync(string artifactId, CancellationToken cancellationToken = default)
    {
        lock (_gate) return Task.FromResult(_byId.GetValueOrDefault(artifactId));
    }

    /// <inheritdoc />
    public Task<ArtifactIndexEntry?> FindByContentAsync(ArtifactScope scope, string type, string sha256, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_byContent.TryGetValue(ContentKey(scope.Tenant, scope.CaseId, scope.Phase, scope.AttemptLabel, type, sha256), out string? id)
                ? _byId[id]
                : null);
        }
    }

    /// <inheritdoc />
    public Task<int> MarkSupersededAsync(IReadOnlyList<string> artifactIds, string supersededBy, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            int changed = 0;
            foreach (string id in artifactIds)
            {
                if (!_byId.TryGetValue(id, out ArtifactIndexEntry? entry) || entry.Manifest.SupersededBy == supersededBy) continue;
                _byId[id] = entry with { Manifest = entry.Manifest with { SupersededBy = supersededBy } };
                changed++;
            }
            return Task.FromResult(changed);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ArtifactIndexEntry>> ListExpiredAsync(string tenant, DateOnly asOf, int limit, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<ArtifactIndexEntry>>(_byId.Values
                .Where(e => e.Manifest.Tenant == tenant && !e.LegalHold && e.Manifest.Retention.Until < asOf)
                .OrderBy(e => e.Manifest.Retention.Until).Take(limit).ToList());
        }
    }

    /// <inheritdoc />
    public Task RemoveAsync(string artifactId, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_byId.Remove(artifactId, out ArtifactIndexEntry? entry))
            {
                _byContent.Remove(ContentKey(entry.Manifest.Tenant, entry.Manifest.CaseId, entry.StoragePhase, entry.AttemptLabel, entry.Manifest.Type, entry.Manifest.Sha256));
            }
        }
        return Task.CompletedTask;
    }

    private static string ContentKey(string tenant, string caseId, string phase, string attempt, string type, string sha256) =>
        $"{tenant}|{caseId}|{phase}|{attempt}|{type}|{sha256}";
}
