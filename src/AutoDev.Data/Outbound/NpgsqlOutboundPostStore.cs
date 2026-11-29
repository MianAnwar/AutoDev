using System.Text.Json;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Data.Postgres;
using Npgsql;

namespace AutoDev.Data.Outbound;

/// <summary>PostgreSQL <see cref="IOutboundPostStore"/> over <c>outbound_posts</c> (migration 0002).</summary>
public sealed class NpgsqlOutboundPostStore(NpgsqlDataSource dataSource) : IOutboundPostStore
{
    /// <inheritdoc />
    public async Task<bool> RecordAsync(OutboundPost post, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection,
            """
            INSERT INTO outbound_posts (tenant, case_id, event_key, target, location, content_sha256, content_ref, posted_at)
            VALUES (@tenant, @case, @key, @target, @location, @sha, @ref::jsonb, @posted)
            ON CONFLICT (tenant, event_key) DO NOTHING
            """)
            .With("tenant", post.Tenant).With("case", post.CaseId).With("key", post.EventKey).With("target", post.Target.ToString())
            .With("location", post.Location).With("sha", post.ContentSha256)
            .With("ref", post.ContentRef is null ? null : JsonSerializer.Serialize(post.ContentRef, ArtifactJson.Options)).With("posted", post.PostedAt);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OutboundPostEntry>> ListAsync(string tenant, DateTimeOffset from, DateTimeOffset to, long afterSequence, int limit,
        CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection,
            """
            SELECT id, tenant, case_id, event_key, target, location, content_sha256, content_ref::text, posted_at FROM outbound_posts
            WHERE tenant = @tenant AND posted_at >= @from AND posted_at < @to AND id > @after
            ORDER BY id LIMIT @limit
            """)
            .With("tenant", tenant).With("from", from).With("to", to).With("after", afterSequence).With("limit", limit);
        var entries = new List<OutboundPostEntry>();
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            ArtifactRef? contentRef = reader.NullableString(7) is { } json ? JsonSerializer.Deserialize<ArtifactRef>(json, ArtifactJson.Options) : null;
            var post = new OutboundPost(reader.GetString(1), reader.GetString(2), reader.GetString(3), Enum.Parse<OutboundTarget>(reader.GetString(4)),
                reader.GetString(5), reader.GetString(6).Trim(), reader.Timestamp(8), contentRef);
            entries.Add(new OutboundPostEntry(reader.GetInt64(0), post));
        }
        return entries;
    }

    /// <inheritdoc />
    public async Task<int> PurgeBeforeAsync(DateTimeOffset before, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection, "DELETE FROM outbound_posts WHERE posted_at < @before").With("before", before);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
