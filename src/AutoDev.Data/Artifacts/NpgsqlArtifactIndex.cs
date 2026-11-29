using System.Text.Json;
using AutoDev.Contracts.Artifacts;
using AutoDev.Data.Postgres;
using Npgsql;

namespace AutoDev.Data.Artifacts;

/// <summary>PostgreSQL <see cref="IArtifactIndex"/> over <c>artifact_index</c> (manifest mirrored as camelCase jsonb).</summary>
public sealed class NpgsqlArtifactIndex(NpgsqlDataSource dataSource) : IArtifactIndex
{
    private const string Columns = "manifest::text, tenant, container, blob_name, phase, attempt_label, worm, legal_hold, superseded_by";

    /// <inheritdoc />
    public async Task<ArtifactIndexEntry> AddOrGetAsync(ArtifactIndexEntry entry, CancellationToken cancellationToken = default)
    {
        ArtifactManifest m = entry.Manifest;
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand insert = Db.Command(connection,
            $"""
            INSERT INTO artifact_index (artifact_id, tenant, case_id, phase, attempt_label, type, sha256, container, blob_name, manifest,
                                        superseded_by, retention_until, legal_hold, worm, created_at)
            VALUES (@id, @tenant, @case, @phase, @attempt, @type, @sha, @container, @blob, @manifest, @superseded, @until, @hold, @worm, @created)
            ON CONFLICT (tenant, case_id, phase, attempt_label, type, sha256) DO NOTHING
            RETURNING {Columns}
            """)
            .With("id", m.ArtifactId).With("tenant", m.Tenant).With("case", m.CaseId).With("phase", entry.StoragePhase).With("attempt", entry.AttemptLabel)
            .With("type", m.Type).With("sha", m.Sha256).With("container", entry.Location.Container).With("blob", entry.Location.Name)
            .WithJson("manifest", JsonSerializer.Serialize(m, ArtifactJson.Options)).With("superseded", m.SupersededBy)
            .With("until", m.Retention.Until).With("hold", entry.LegalHold).With("worm", entry.Worm).With("created", m.CreatedAt);
        if ((await ReadAllAsync(insert, cancellationToken)).FirstOrDefault() is { } added) return added;
        await using NpgsqlCommand existing = Db.Command(connection,
            $"SELECT {Columns} FROM artifact_index WHERE tenant = @tenant AND case_id = @case AND phase = @phase AND attempt_label = @attempt AND type = @type AND sha256 = @sha")
            .With("tenant", m.Tenant).With("case", m.CaseId).With("phase", entry.StoragePhase).With("attempt", entry.AttemptLabel)
            .With("type", m.Type).With("sha", m.Sha256);
        return (await ReadAllAsync(existing, cancellationToken)).Single();
    }

    /// <inheritdoc />
    public async Task<ArtifactIndexEntry?> FindAsync(string artifactId, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection, $"SELECT {Columns} FROM artifact_index WHERE artifact_id = @id").With("id", artifactId);
        return (await ReadAllAsync(command, cancellationToken)).SingleOrDefault();
    }

    /// <inheritdoc />
    public async Task<ArtifactIndexEntry?> FindByContentAsync(ArtifactScope scope, string type, string sha256, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection,
            $"SELECT {Columns} FROM artifact_index WHERE tenant = @tenant AND case_id = @case AND phase = @phase AND attempt_label = @attempt AND type = @type AND sha256 = @sha")
            .With("tenant", scope.Tenant).With("case", scope.CaseId).With("phase", scope.Phase).With("attempt", scope.AttemptLabel)
            .With("type", type).With("sha", sha256);
        return (await ReadAllAsync(command, cancellationToken)).SingleOrDefault();
    }

    /// <inheritdoc />
    public async Task<int> MarkSupersededAsync(IReadOnlyList<string> artifactIds, string supersededBy, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection,
            """
            UPDATE artifact_index
            SET superseded_by = @by, manifest = jsonb_set(manifest, '{supersededBy}', to_jsonb(@by::text))
            WHERE artifact_id = ANY(@ids) AND superseded_by IS DISTINCT FROM @by
            """)
            .With("by", supersededBy).With("ids", artifactIds.ToArray());
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ArtifactIndexEntry>> ListExpiredAsync(string tenant, DateOnly asOf, int limit, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection,
            $"SELECT {Columns} FROM artifact_index WHERE tenant = @tenant AND NOT legal_hold AND retention_until < @asOf ORDER BY retention_until LIMIT @limit")
            .With("tenant", tenant).With("asOf", asOf).With("limit", limit);
        return await ReadAllAsync(command, cancellationToken);
    }

    /// <inheritdoc />
    public async Task RemoveAsync(string artifactId, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection, "DELETE FROM artifact_index WHERE artifact_id = @id").With("id", artifactId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<IReadOnlyList<ArtifactIndexEntry>> ReadAllAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        var entries = new List<ArtifactIndexEntry>();
        await using NpgsqlDataReader r = await command.ExecuteReaderAsync(cancellationToken);
        while (await r.ReadAsync(cancellationToken))
        {
            ArtifactManifest manifest = JsonSerializer.Deserialize<ArtifactManifest>(r.GetString(0), ArtifactJson.Options)!;
            entries.Add(new ArtifactIndexEntry(manifest with { SupersededBy = r.NullableString(8) }, new BlobLocation(r.GetString(1), r.GetString(2), r.GetString(3)),
                r.GetString(4), r.GetString(5), r.GetBoolean(6), r.GetBoolean(7)));
        }
        return entries;
    }
}
