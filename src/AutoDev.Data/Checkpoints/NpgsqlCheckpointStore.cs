using System.Text.Json;
using AutoDev.Contracts;
using AutoDev.Contracts.Artifacts;
using AutoDev.Data.Postgres;
using Npgsql;

namespace AutoDev.Data.Checkpoints;

/// <summary>PostgreSQL <see cref="ICheckpointStore"/> over <c>agent_checkpoints</c> with a conditional upsert.</summary>
public sealed class NpgsqlCheckpointStore(NpgsqlDataSource dataSource) : ICheckpointStore
{
    /// <inheritdoc />
    public async Task<bool> TryAdvanceAsync(CheckpointPointer pointer, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection,
            """
            INSERT INTO agent_checkpoints (agent_run_id, attempt, turn, checkpoint, updated_at) VALUES (@run, @attempt, @turn, @checkpoint, @at)
            ON CONFLICT (agent_run_id) DO UPDATE
            SET attempt = EXCLUDED.attempt, turn = EXCLUDED.turn, checkpoint = EXCLUDED.checkpoint, updated_at = EXCLUDED.updated_at
            WHERE (agent_checkpoints.attempt, agent_checkpoints.turn) < (EXCLUDED.attempt, EXCLUDED.turn)
            """)
            .With("run", pointer.AgentRunId).With("attempt", pointer.Attempt).With("turn", pointer.Turn)
            .WithJson("checkpoint", JsonSerializer.Serialize(pointer.Checkpoint, ArtifactJson.Options)).With("at", pointer.UpdatedAt);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    /// <inheritdoc />
    public async Task<CheckpointPointer?> GetLatestAsync(string agentRunId, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection,
            "SELECT attempt, turn, checkpoint::text, updated_at FROM agent_checkpoints WHERE agent_run_id = @run").With("run", agentRunId);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        return new CheckpointPointer(agentRunId, reader.GetInt32(0), reader.GetInt32(1),
            JsonSerializer.Deserialize<ArtifactRef>(reader.GetString(2), ArtifactJson.Options)!, reader.Timestamp(3));
    }
}
