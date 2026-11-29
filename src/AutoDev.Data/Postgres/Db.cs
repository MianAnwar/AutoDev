using Npgsql;
using NpgsqlTypes;

namespace AutoDev.Data.Postgres;

/// <summary>Small Npgsql helpers shared by the stores.</summary>
internal static class Db
{
    /// <summary>Opens a command on <paramref name="connection"/> with positional-free named parameters.</summary>
    public static NpgsqlCommand Command(NpgsqlConnection connection, string sql, NpgsqlTransaction? transaction = null) =>
        new(sql, connection, transaction);

    /// <summary>Adds a parameter; DateTimeOffset values are normalized to UTC as Npgsql requires for timestamptz.</summary>
    public static NpgsqlCommand With(this NpgsqlCommand command, string name, object? value)
    {
        object normalized = value switch
        {
            null => DBNull.Value,
            DateTimeOffset dto => dto.ToUniversalTime(),
            _ => value,
        };
        command.Parameters.AddWithValue(name, normalized);
        return command;
    }

    /// <summary>Adds a jsonb parameter.</summary>
    public static NpgsqlCommand WithJson(this NpgsqlCommand command, string name, string json)
    {
        command.Parameters.Add(new NpgsqlParameter(name, NpgsqlDbType.Jsonb) { Value = json });
        return command;
    }

    /// <summary>Reads a nullable string.</summary>
    public static string? NullableString(this NpgsqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    /// <summary>Reads a timestamptz.</summary>
    public static DateTimeOffset Timestamp(this NpgsqlDataReader reader, int ordinal) => reader.GetFieldValue<DateTimeOffset>(ordinal);

    /// <summary>Reads a nullable timestamptz.</summary>
    public static DateTimeOffset? NullableTimestamp(this NpgsqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<DateTimeOffset>(ordinal);
}
