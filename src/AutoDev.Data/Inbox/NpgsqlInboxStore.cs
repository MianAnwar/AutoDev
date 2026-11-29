using AutoDev.Data.Postgres;
using Npgsql;

namespace AutoDev.Data.Inbox;

/// <summary>
/// PostgreSQL <see cref="IInboxStore"/> over <c>inbox_events</c>; claims use <c>FOR UPDATE SKIP LOCKED</c>. Actor tokens
/// live in <c>actor_token</c> (migration 0002), never in <c>routing</c>.
/// </summary>
public sealed class NpgsqlInboxStore(NpgsqlDataSource dataSource) : IInboxStore
{
    private const string Columns =
        "key, source, blob_ref, body_sha256, received_at, routing::text, expires_at, synthetic, status, attempts, last_error_code, case_id, dispatched_at, " +
        "actor_token, actor_token_expires_at";

    /// <inheritdoc />
    public async Task<bool> TryInsertAsync(InboxRow row, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection,
            """
            INSERT INTO inbox_events (key, source, blob_ref, body_sha256, received_at, routing, synthetic, expires_at, actor_token, actor_token_expires_at)
            VALUES (@key, @source, @blob, @sha, @received, @routing, @synthetic, @expires, @token, @tokenExpires)
            ON CONFLICT (key) DO NOTHING
            """)
            .With("key", row.Key).With("source", row.Source).With("blob", row.BlobRef).With("sha", row.BodySha256)
            .With("received", row.ReceivedAt).WithJson("routing", row.RoutingJson).With("synthetic", row.Synthetic).With("expires", row.ExpiresAt)
            .With("token", row.ActorToken?.Token).With("tokenExpires", row.ActorToken?.ExpiresAt);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<InboxEntry>> ClaimPendingAsync(int max, TimeSpan leaseFor, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection,
            $"""
            UPDATE inbox_events SET leased_until = @until
            WHERE key IN (
                SELECT key FROM inbox_events
                WHERE status = 'pending' AND (leased_until IS NULL OR leased_until <= @now) AND (not_before IS NULL OR not_before <= @now)
                ORDER BY received_at
                LIMIT @max
                FOR UPDATE SKIP LOCKED)
            RETURNING {Columns}
            """)
            .With("until", now + leaseFor).With("now", now).With("max", max);
        return await ReadAllAsync(command, cancellationToken);
    }

    /// <inheritdoc />
    public async Task MarkDispatchedAsync(string key, string caseId, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection,
            """
            UPDATE inbox_events
            SET status = 'dispatched', case_id = @case, dispatched_at = @now, leased_until = NULL, actor_token = NULL, actor_token_expires_at = NULL
            WHERE key = @key
            """)
            .With("case", caseId).With("now", now).With("key", key);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <inheritdoc />
    public Task<InboxStatus> RecordFailureAsync(string key, string errorCode, DateTimeOffset now, CancellationToken cancellationToken = default) =>
        RecordFailureAsync(key, errorCode, now, now, cancellationToken);

    /// <inheritdoc />
    public async Task<InboxStatus> RecordFailureAsync(string key, string errorCode, DateTimeOffset now, DateTimeOffset notBefore,
        CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection,
            """
            UPDATE inbox_events
            SET attempts = attempts + 1, last_error_code = @code, leased_until = NULL, not_before = @notBefore,
                status = CASE WHEN attempts + 1 >= @max THEN 'parked' ELSE 'pending' END
            WHERE key = @key
            RETURNING status
            """)
            .With("code", errorCode).With("notBefore", notBefore).With("max", IInboxStore.MaxDispatchAttempts).With("key", key);
        object? status = await command.ExecuteScalarAsync(cancellationToken) ?? throw new KeyNotFoundException($"No inbox row {key}");
        return ParseStatus((string)status);
    }

    /// <inheritdoc />
    public async Task<InboxEntry?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection, $"SELECT {Columns} FROM inbox_events WHERE key = @key").With("key", key);
        return (await ReadAllAsync(command, cancellationToken)).SingleOrDefault();
    }

    /// <inheritdoc />
    public async Task<int> PurgeExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection, "DELETE FROM inbox_events WHERE expires_at <= @now").With("now", now);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<int> PurgeExpiredActorTokensAsync(DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection,
            "UPDATE inbox_events SET actor_token = NULL, actor_token_expires_at = NULL WHERE actor_token IS NOT NULL AND actor_token_expires_at <= @now")
            .With("now", now);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<List<InboxEntry>> ReadAllAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        var entries = new List<InboxEntry>();
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            InboxActorToken? token = reader.NullableString(13) is { } value ? new InboxActorToken(value, reader.Timestamp(14)) : null;
            var row = new InboxRow(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3).Trim(),
                reader.Timestamp(4), reader.GetString(5), reader.Timestamp(6), reader.GetBoolean(7), token);
            entries.Add(new InboxEntry(row, ParseStatus(reader.GetString(8)), reader.GetInt32(9), reader.NullableString(10),
                reader.NullableString(11), reader.NullableTimestamp(12)));
        }
        return entries;
    }

    private static InboxStatus ParseStatus(string status) => status switch
    {
        "pending" => InboxStatus.Pending,
        "dispatched" => InboxStatus.Dispatched,
        "parked" => InboxStatus.Parked,
        _ => throw new InvalidOperationException($"Unknown inbox status {status}"),
    };
}
