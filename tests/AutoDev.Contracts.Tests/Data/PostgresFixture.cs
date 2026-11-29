using AutoDev.Data.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace AutoDev.Contracts.Tests.Data;

/// <summary>
/// A real PostgreSQL for the Npgsql stores, enabled by AUTODEV_TEST_PG (a connection string to a throwaway database,
/// for example a <c>postgres:17</c> container). Without it the PostgreSQL tests are skipped.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    public const string Variable = "AUTODEV_TEST_PG";

    public NpgsqlDataSource? DataSource { get; private set; }

    public async ValueTask InitializeAsync()
    {
        string? connectionString = Environment.GetEnvironmentVariable(Variable);
        if (string.IsNullOrWhiteSpace(connectionString)) return;
        DataSource = NpgsqlDataSource.Create(connectionString);
        await new PostgresMigrator(DataSource, NullLogger<PostgresMigrator>.Instance).MigrateAsync();
    }

    /// <summary>The data source, or a skip when PostgreSQL is not configured.</summary>
    public NpgsqlDataSource Require()
    {
        Assert.SkipWhen(DataSource is null, $"Set {Variable} to run the PostgreSQL tests");
        return DataSource!;
    }

    public async ValueTask DisposeAsync()
    {
        if (DataSource is not null) await DataSource.DisposeAsync();
    }
}
