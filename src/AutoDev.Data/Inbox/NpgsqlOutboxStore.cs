using AutoDev.Data.Postgres;
using Npgsql;

namespace AutoDev.Data.Inbox;

/// <summary>PostgreSQL <see cref="IOutboxStore"/> over <c>outbox_events</c>.</summary>
public sealed class NpgsqlOutboxStore(NpgsqlDataSource dataSource) : IOutboxStore
{
    /// <inheritdoc />
    public async Task EnqueueAsync(string topic, string key, string payloadJson, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await EnqueueAsync(connection, null, topic, key, payloadJson, now, cancellationToken);
    }

    /// <summary>Enqueues inside an existing transaction.</summary>
    internal static async Task EnqueueAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction, string topic, string key, string payloadJson,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = Db.Command(connection,
            "INSERT INTO outbox_events (topic, key, payload, created_at) VALUES (@topic, @key, @payload, @now)", transaction)
            .With("topic", topic).With("key", key).WithJson("payload", payloadJson).With("now", now);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OutboxMessage>> ReadUnpublishedAsync(int max, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection,
            "SELECT id, topic, key, payload::text, created_at FROM outbox_events WHERE published_at IS NULL ORDER BY id LIMIT @max")
            .With("max", max);
        var messages = new List<OutboxMessage>();
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            messages.Add(new OutboxMessage(reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.Timestamp(4)));
        return messages;
    }

    /// <inheritdoc />
    public async Task MarkPublishedAsync(IReadOnlyList<long> ids, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection, "UPDATE outbox_events SET published_at = @now WHERE id = ANY(@ids)")
            .With("now", now).With("ids", ids.ToArray());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
