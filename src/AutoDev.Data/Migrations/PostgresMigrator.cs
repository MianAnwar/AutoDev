using AutoDev.Data.Postgres;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace AutoDev.Data.Migrations;

/// <summary>
/// Applies the embedded migrations under a session advisory lock, so concurrent hosts migrate once. Each migration runs in
/// its own transaction and is recorded in <c>schema_migrations</c> with its SHA-256; an applied migration whose text
/// changed fails the run.
/// </summary>
public sealed partial class PostgresMigrator(NpgsqlDataSource dataSource, ILogger<PostgresMigrator> logger)
{
    /// <summary>The advisory lock key ("AUTODEV" in ASCII).</summary>
    public const long LockKey = 0x4155544F444556;

    /// <summary>Applies pending migrations; returns the versions applied by this call.</summary>
    public async Task<IReadOnlyList<int>> MigrateAsync(CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using (NpgsqlCommand acquire = Db.Command(connection, "SELECT pg_advisory_lock(@key)").With("key", LockKey))
        {
            await acquire.ExecuteNonQueryAsync(cancellationToken);
        }
        try
        {
            await using (NpgsqlCommand create = Db.Command(connection,
                """
                CREATE TABLE IF NOT EXISTS schema_migrations (
                    version    integer PRIMARY KEY,
                    name       text        NOT NULL,
                    sha256     char(64)    NOT NULL,
                    applied_at timestamptz NOT NULL DEFAULT now())
                """))
            {
                await create.ExecuteNonQueryAsync(cancellationToken);
            }

            Dictionary<int, string> applied = await AppliedAsync(connection, cancellationToken);
            var appliedNow = new List<int>();
            foreach (Migration migration in MigrationCatalog.All)
            {
                if (applied.TryGetValue(migration.Version, out string? sha))
                {
                    if (sha.Trim() != migration.Sha256) throw new InvalidOperationException($"Migration {migration.Version} changed after it was applied");
                    continue;
                }
                await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
                await using (NpgsqlCommand apply = Db.Command(connection, migration.Sql, transaction))
                {
                    await apply.ExecuteNonQueryAsync(cancellationToken);
                }
                await using (NpgsqlCommand record = Db.Command(connection,
                    "INSERT INTO schema_migrations (version, name, sha256) VALUES (@version, @name, @sha)", transaction)
                    .With("version", migration.Version).With("name", migration.Name).With("sha", migration.Sha256))
                {
                    await record.ExecuteNonQueryAsync(cancellationToken);
                }
                await transaction.CommitAsync(cancellationToken);
                LogApplied(migration.Version, migration.Name);
                appliedNow.Add(migration.Version);
            }
            return appliedNow;
        }
        finally
        {
            await using NpgsqlCommand release = Db.Command(connection, "SELECT pg_advisory_unlock(@key)").With("key", LockKey);
            await release.ExecuteNonQueryAsync(CancellationToken.None);
        }
    }

    private static async Task<Dictionary<int, string>> AppliedAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        var applied = new Dictionary<int, string>();
        await using NpgsqlCommand command = Db.Command(connection, "SELECT version, sha256 FROM schema_migrations");
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) applied[reader.GetInt32(0)] = reader.GetString(1);
        return applied;
    }

    [LoggerMessage(EventId = 10, Level = LogLevel.Information, Message = "Applied schema migration {Version} {Name}")]
    private partial void LogApplied(int version, string name);
}
