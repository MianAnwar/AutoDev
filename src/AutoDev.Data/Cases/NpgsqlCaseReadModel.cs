using System.Text.Json;
using AutoDev.Contracts;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Cases;
using AutoDev.Data.Postgres;
using Npgsql;

namespace AutoDev.Data.Cases;

/// <summary>
/// PostgreSQL <see cref="ICaseReadModel"/> over <c>case_read_model</c>. The PR index columns are generated from the stored
/// status (migration 0002).
/// </summary>
public sealed class NpgsqlCaseReadModel(NpgsqlDataSource dataSource) : ICaseReadModel
{
    /// <inheritdoc />
    public async Task UpsertAsync(CaseStatus status, DateTimeOffset at, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await UpsertAsync(connection, null, status, at, cancellationToken);
    }

    /// <summary>Upserts inside an existing transaction.</summary>
    internal static async Task UpsertAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction, CaseStatus status, DateTimeOffset at,
        CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = Db.Command(connection,
            """
            INSERT INTO case_read_model (case_id, tenant, state, state_entered_at, status, updated_at)
            VALUES (@case, @tenant, @state, @entered, @status, @at)
            ON CONFLICT (case_id) DO UPDATE
            SET state = EXCLUDED.state, state_entered_at = EXCLUDED.state_entered_at, status = EXCLUDED.status, updated_at = EXCLUDED.updated_at
            WHERE case_read_model.updated_at <= EXCLUDED.updated_at
            """, transaction)
            .With("case", status.CaseId).With("tenant", status.Tenant).With("state", status.State.ToString())
            .With("entered", status.StateEnteredAt).WithJson("status", JsonSerializer.Serialize(status, ArtifactJson.Options)).With("at", at);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<CaseStatus?> GetAsync(string caseId, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection, "SELECT status::text FROM case_read_model WHERE case_id = @case").With("case", caseId);
        return await command.ExecuteScalarAsync(cancellationToken) is string json ? JsonSerializer.Deserialize<CaseStatus>(json, ArtifactJson.Options) : null;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<CaseStatus>> ListAsync(string tenant, string? state, int limit, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection,
            "SELECT status::text FROM case_read_model WHERE tenant = @tenant AND (@state::text IS NULL OR state = @state) ORDER BY updated_at DESC LIMIT @limit")
            .With("tenant", tenant).With("state", state).With("limit", limit);
        var result = new List<CaseStatus>();
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(JsonSerializer.Deserialize<CaseStatus>(reader.GetString(0), ArtifactJson.Options)!);
        return result;
    }

    /// <inheritdoc />
    public async Task<CaseStatus?> FindByPrAsync(string tenant, RepoId repo, int number, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection,
            """
            SELECT status::text FROM case_read_model
            WHERE tenant = @tenant AND pr_repo = lower(@repo) AND pr_number = @number
            ORDER BY updated_at DESC LIMIT 1
            """)
            .With("tenant", tenant).With("repo", repo.FullName()).With("number", number);
        return await command.ExecuteScalarAsync(cancellationToken) is string json ? JsonSerializer.Deserialize<CaseStatus>(json, ArtifactJson.Options) : null;
    }
}
