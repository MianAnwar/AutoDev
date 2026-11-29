using AutoDev.Data.Postgres;
using Npgsql;

namespace AutoDev.Data.Idempotency;

/// <summary>PostgreSQL <see cref="IIdempotencyStore"/> over <c>idempotency_keys</c>.</summary>
public sealed class NpgsqlIdempotencyStore(NpgsqlDataSource dataSource) : IIdempotencyStore
{
    /// <inheritdoc />
    public async Task<string?> TryGetAsync(string key, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection, "SELECT value::text FROM idempotency_keys WHERE key = @key").With("key", key);
        return await command.ExecuteScalarAsync(cancellationToken) as string;
    }

    /// <inheritdoc />
    public async Task<IdempotencyClaim> PutIfAbsentAsync(string key, string scope, string valueJson, DateTimeOffset now, DateTimeOffset expiresAt,
        CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand insert = Db.Command(connection,
            """
            INSERT INTO idempotency_keys (key, scope, value, created_at, expires_at) VALUES (@key, @scope, @value, @now, @expires)
            ON CONFLICT (key) DO NOTHING
            """)
            .With("key", key).With("scope", scope).WithJson("value", valueJson).With("now", now).With("expires", expiresAt);
        if (await insert.ExecuteNonQueryAsync(cancellationToken) == 1) return new IdempotencyClaim(true, valueJson);
        await using NpgsqlCommand read = Db.Command(connection, "SELECT value::text FROM idempotency_keys WHERE key = @key").With("key", key);
        return new IdempotencyClaim(false, (string)(await read.ExecuteScalarAsync(cancellationToken))!);
    }

    /// <inheritdoc />
    public async Task<int> PurgeExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection, "DELETE FROM idempotency_keys WHERE expires_at <= @now").With("now", now);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
