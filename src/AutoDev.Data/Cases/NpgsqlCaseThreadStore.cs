using AutoDev.Contracts;
using AutoDev.Data.Postgres;
using Npgsql;

namespace AutoDev.Data.Cases;

/// <summary>PostgreSQL <see cref="ICaseThreadStore"/> over <c>case_threads</c> and <c>case_id_sequences</c>.</summary>
public sealed class NpgsqlCaseThreadStore(NpgsqlDataSource dataSource) : ICaseThreadStore
{
    private const string Columns = "case_id, thread_key, tenant, created_at, reopen_of";

    /// <inheritdoc />
    public async Task<CaseThreadResult> GetOrCreateAsync(string threadKey, string tenant, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (await FindByThreadAsync(threadKey, cancellationToken) is { } existing) return new CaseThreadResult(existing, false);
            await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
            await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
            string caseId = await NextCaseIdAsync(connection, transaction, now, cancellationToken);
            await using NpgsqlCommand insert = Db.Command(connection,
                $"""
                INSERT INTO case_threads (case_id, thread_key, tenant, created_at) VALUES (@case, @thread, @tenant, @now)
                ON CONFLICT (thread_key) WHERE superseded_at IS NULL DO NOTHING
                RETURNING {Columns}
                """, transaction)
                .With("case", caseId).With("thread", threadKey).With("tenant", tenant).With("now", now);
            CaseThread? created = await ReadOneAsync(insert, cancellationToken);
            if (created is not null)
            {
                await transaction.CommitAsync(cancellationToken);
                return new CaseThreadResult(created, true);
            }
            await transaction.RollbackAsync(cancellationToken);                 // a concurrent dispatcher won; read its mapping
        }
        throw new InvalidOperationException("Could not map the thread to a case");
    }

    /// <inheritdoc />
    public async Task<CaseThread?> FindByThreadAsync(string threadKey, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection,
            $"SELECT {Columns} FROM case_threads WHERE thread_key = @thread AND superseded_at IS NULL").With("thread", threadKey);
        return await ReadOneAsync(command, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<CaseThread?> FindByCaseAsync(string caseId, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection, $"SELECT {Columns} FROM case_threads WHERE case_id = @case").With("case", caseId);
        return await ReadOneAsync(command, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<CaseThread> ReopenAsync(string threadKey, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        CaseThread reopened = await ReopenCoreAsync(connection, transaction, threadKey, null, now, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return reopened;
    }

    /// <inheritdoc />
    public async Task<CaseThread> ReopenAsync(string threadKey, string inboxKey, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        // Serialize reopens of one thread, so a concurrent redelivery waits and then finds this reopen by its inbox key.
        await using (NpgsqlCommand lockThread = Db.Command(connection, "SELECT pg_advisory_xact_lock(hashtextextended(@thread, 0))", transaction)
            .With("thread", threadKey))
        {
            await lockThread.ExecuteNonQueryAsync(cancellationToken);
        }
        await using NpgsqlCommand find = Db.Command(connection, $"SELECT {Columns} FROM case_threads WHERE reopen_inbox_key = @inbox", transaction)
            .With("inbox", inboxKey);
        CaseThread reopened = await ReadOneAsync(find, cancellationToken)
            ?? await ReopenCoreAsync(connection, transaction, threadKey, inboxKey, now, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return reopened;
    }

    private static async Task<CaseThread> ReopenCoreAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string threadKey, string? inboxKey,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using NpgsqlCommand supersede = Db.Command(connection,
            "UPDATE case_threads SET superseded_at = @now WHERE thread_key = @thread AND superseded_at IS NULL RETURNING case_id, tenant", transaction)
            .With("now", now).With("thread", threadKey);
        string current, tenant;
        await using (NpgsqlDataReader reader = await supersede.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken)) throw new KeyNotFoundException("The thread has no case to reopen");
            current = reader.GetString(0);
            tenant = reader.GetString(1);
        }
        string caseId = await NextCaseIdAsync(connection, transaction, now, cancellationToken);
        await using NpgsqlCommand insert = Db.Command(connection,
            $"""
            INSERT INTO case_threads (case_id, thread_key, tenant, created_at, reopen_of, reopen_inbox_key)
            VALUES (@case, @thread, @tenant, @now, @reopen, @inbox)
            RETURNING {Columns}
            """, transaction)
            .With("case", caseId).With("thread", threadKey).With("tenant", tenant).With("now", now).With("reopen", current).With("inbox", inboxKey);
        return await ReadOneAsync(insert, cancellationToken) ?? throw new InvalidOperationException("Reopen insert returned no row");
    }

    private static async Task<string> NextCaseIdAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, DateTimeOffset now, CancellationToken cancellationToken)
    {
        int year = now.UtcDateTime.Year;
        await using NpgsqlCommand command = Db.Command(connection,
            """
            INSERT INTO case_id_sequences (year, last_value) VALUES (@year, 1)
            ON CONFLICT (year) DO UPDATE SET last_value = case_id_sequences.last_value + 1
            RETURNING last_value
            """, transaction).With("year", year);
        long sequence = (long)(await command.ExecuteScalarAsync(cancellationToken))!;
        return Identifiers.CaseId(year, sequence);
    }

    private static async Task<CaseThread?> ReadOneAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        return new CaseThread(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.Timestamp(3), reader.NullableString(4));
    }
}
