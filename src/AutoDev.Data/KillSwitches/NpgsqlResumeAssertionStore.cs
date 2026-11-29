using AutoDev.Data.Postgres;
using Npgsql;

namespace AutoDev.Data.KillSwitches;

/// <summary>PostgreSQL <see cref="IResumeAssertionStore"/> over <c>resume_assertions</c> (migration 0002).</summary>
public sealed class NpgsqlResumeAssertionStore(NpgsqlDataSource dataSource) : IResumeAssertionStore
{
    private const string Columns = "command_id, actor_oid, token, expires_at, created_at";

    /// <inheritdoc />
    public async Task<IReadOnlyList<ResumeAssertion>> AddAsync(ResumeAssertion assertion, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (NpgsqlCommand upsert = Db.Command(connection,
            """
            INSERT INTO resume_assertions (command_id, actor_oid, token, expires_at, created_at)
            VALUES (@command, @oid, @token, @expires, @created)
            ON CONFLICT (command_id, actor_oid) DO UPDATE
            SET token = EXCLUDED.token, expires_at = EXCLUDED.expires_at, created_at = EXCLUDED.created_at
            """, transaction)
            .With("command", assertion.CommandId).With("oid", assertion.ActorOid).With("token", assertion.Token)
            .With("expires", assertion.ExpiresAt).With("created", assertion.CreatedAt))
        {
            await upsert.ExecuteNonQueryAsync(cancellationToken);
        }
        await using (NpgsqlCommand prune = Db.Command(connection, "DELETE FROM resume_assertions WHERE command_id = @command AND expires_at <= @now", transaction)
            .With("command", assertion.CommandId).With("now", now))
        {
            await prune.ExecuteNonQueryAsync(cancellationToken);
        }
        IReadOnlyList<ResumeAssertion> live = await LiveAsync(connection, transaction, assertion.CommandId, now, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return live;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ResumeAssertion>> GetAsync(string commandId, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await LiveAsync(connection, null, commandId, now, cancellationToken);
    }

    /// <inheritdoc />
    public async Task ClearAsync(string commandId, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection, "DELETE FROM resume_assertions WHERE command_id = @command").With("command", commandId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<int> PurgeExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection, "DELETE FROM resume_assertions WHERE expires_at <= @now").With("now", now);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<IReadOnlyList<ResumeAssertion>> LiveAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction, string commandId,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = Db.Command(connection,
            $"SELECT {Columns} FROM resume_assertions WHERE command_id = @command AND expires_at > @now ORDER BY created_at, actor_oid COLLATE \"C\"", transaction)
            .With("command", commandId).With("now", now);
        var live = new List<ResumeAssertion>();
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            live.Add(new ResumeAssertion(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.Timestamp(3), reader.Timestamp(4)));
        return live;
    }
}
