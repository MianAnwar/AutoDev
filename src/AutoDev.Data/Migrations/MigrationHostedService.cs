using Microsoft.Extensions.Hosting;

namespace AutoDev.Data.Migrations;

/// <summary>Runs <see cref="PostgresMigrator"/> at host start when <c>AutoDev:Data:MigrateOnStart</c> is true.</summary>
public sealed class MigrationHostedService(PostgresMigrator migrator) : IHostedService
{
    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken) => migrator.MigrateAsync(cancellationToken);

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
