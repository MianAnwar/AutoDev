using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Model;
using AutoDev.Data.Postgres;
using Npgsql;

namespace AutoDev.Data.KillSwitches;

/// <summary>PostgreSQL <see cref="IKillSwitchStore"/> over <c>kill_switches</c> (released rows stay as history).</summary>
public sealed class NpgsqlKillSwitchStore(NpgsqlDataSource dataSource) : IKillSwitchStore
{
    private const string Columns = "id, level, scope_kind, scope_value, reason_code, engaged_at, command_id";

    /// <inheritdoc />
    public async Task<KillSwitchState> EngageAsync(KillSwitchEngagement engagement, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction tx = await connection.BeginTransactionAsync(cancellationToken);
        await using (NpgsqlCommand existing = Db.Command(connection,
            $"""
            SELECT {Columns} FROM kill_switches
            WHERE released_at IS NULL AND level = @level AND scope_kind = @kind AND scope_value IS NOT DISTINCT FROM @value
            FOR UPDATE
            """, tx)
            .With("level", engagement.Level.ToString()).With("kind", engagement.Scope.Kind.ToString()).With("value", engagement.Scope.Value))
        {
            if ((await ReadAllAsync(existing, cancellationToken)).FirstOrDefault() is { } active) return active;
        }
        var state = new KillSwitchState($"ks_{Guid.NewGuid():N}", engagement.Level, engagement.Scope, engagement.ReasonCode, engagement.Now, engagement.CommandId);
        await using (NpgsqlCommand insert = Db.Command(connection,
            """
            INSERT INTO kill_switches (id, level, scope_kind, scope_value, reason_code, command_id, engaged_at, engaged_by_hash)
            VALUES (@id, @level, @kind, @value, @reason, @command, @at, @by)
            """, tx)
            .With("id", state.Id).With("level", state.Level.ToString()).With("kind", state.Scope.Kind.ToString()).With("value", state.Scope.Value)
            .With("reason", state.ReasonCode).With("command", state.CommandId).With("at", state.EngagedAt).With("by", engagement.EngagedByHash))
        {
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }
        await tx.CommitAsync(cancellationToken);
        return state;
    }

    /// <inheritdoc />
    public async Task<bool> ReleaseAsync(string id, DateTimeOffset now, string? releasedByHash = null, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection,
            "UPDATE kill_switches SET released_at = @now, released_by_hash = @by WHERE id = @id AND released_at IS NULL")
            .With("now", now).With("by", releasedByHash).With("id", id);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<KillSwitchState>> GetActiveAsync(CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection, $"SELECT {Columns} FROM kill_switches WHERE released_at IS NULL ORDER BY engaged_at");
        return await ReadAllAsync(command, cancellationToken);
    }

    private static async Task<IReadOnlyList<KillSwitchState>> ReadAllAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        var result = new List<KillSwitchState>();
        await using NpgsqlDataReader r = await command.ExecuteReaderAsync(cancellationToken);
        while (await r.ReadAsync(cancellationToken))
        {
            var scope = new KillSwitchScope(Enum.Parse<KillSwitchScopeKind>(r.GetString(2)), r.NullableString(3));
            result.Add(new KillSwitchState(r.GetString(0), Enum.Parse<PauseLevel>(r.GetString(1)), scope, r.GetString(4), r.Timestamp(5), r.NullableString(6)));
        }
        return result;
    }
}
