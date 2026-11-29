using AutoDev.Data;
using AutoDev.Data.Artifacts;
using AutoDev.Data.Budget;
using AutoDev.Data.Cases;
using AutoDev.Data.Checkpoints;
using AutoDev.Data.Idempotency;
using AutoDev.Data.Inbox;
using AutoDev.Data.KillSwitches;
using AutoDev.Data.Ledger;
using AutoDev.Data.Migrations;
using AutoDev.Data.Outbound;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AutoDev.Contracts.Tests.Data;

/// <summary><c>AddAutoDevData</c> picks implementations by <c>AutoDev:Mode</c> and fails fast in Production without settings.</summary>
public sealed class DataRegistrationTests
{
    private static ServiceProvider Build(Dictionary<string, string?> settings) =>
        new ServiceCollection().AddLogging().AddAutoDevData(new ConfigurationBuilder().AddInMemoryCollection(settings).Build()).BuildServiceProvider();

    [Fact]
    public void Local_mode_resolves_in_memory_stores()
    {
        using ServiceProvider sp = Build(new() { ["AutoDev:Mode"] = "Local" });
        Assert.IsType<InMemoryInboxStore>(sp.GetRequiredService<IInboxStore>());
        Assert.IsType<InMemoryLedgerStore>(sp.GetRequiredService<ILedgerStore>());
        Assert.IsType<InMemoryBudgetLedger>(sp.GetRequiredService<IBudgetLedger>());
        Assert.IsType<InMemoryBlobBackend>(sp.GetRequiredService<IBlobBackend>());
        Assert.IsType<ArtifactStore>(sp.GetRequiredService<IArtifactStore>());
        foreach (Type store in new[] { typeof(IOutboxStore), typeof(ICaseThreadStore), typeof(ICaseReadModel), typeof(IIdempotencyStore),
                     typeof(ICaseTransitionRecorder), typeof(IKillSwitchStore), typeof(ICheckpointStore), typeof(IArtifactIndex), typeof(LedgerAnchorService) })
        {
            Assert.NotNull(sp.GetRequiredService(store));
        }
        Assert.IsType<InMemoryResumeAssertionStore>(sp.GetRequiredService<IResumeAssertionStore>());
        Assert.IsType<InMemoryOutboundPostStore>(sp.GetRequiredService<IOutboundPostStore>());
    }

    [Fact]
    public void Production_requires_connection_string_entra_auth_and_storage_accounts()
    {
        using ServiceProvider sp = Build(new() { ["AutoDev:Mode"] = "Production" });
        var data = Assert.Throws<OptionsValidationException>(() => sp.GetRequiredService<IOptions<DataOptions>>().Value);
        Assert.Contains(data.Failures, f => f.Contains("ConnectionString"));
        Assert.Contains(data.Failures, f => f.Contains("Entra"));
        var artifacts = Assert.Throws<OptionsValidationException>(() => sp.GetRequiredService<IOptions<ArtifactStoreOptions>>().Value);
        Assert.Contains(artifacts.Failures, f => f.Contains("Accounts"));
    }

    [Fact]
    public void Production_with_settings_resolves_postgres_and_azure_blob()
    {
        using ServiceProvider sp = Build(new()
        {
            ["AutoDev:Mode"] = "Production",
            ["AutoDev:Data:ConnectionString"] = "Host=pg.ssi.test;Database=autodev;Username=autodev-integrations",
            ["AutoDev:Data:UseEntraAuth"] = "true",
            ["AutoDev:Artifacts:Accounts:ssi-core"] = "https://sthorizoncore.blob.core.windows.net",
            ["AutoDev:Artifacts:Environment"] = "prod",
        });
        Assert.IsType<NpgsqlInboxStore>(sp.GetRequiredService<IInboxStore>());
        Assert.IsType<NpgsqlLedgerStore>(sp.GetRequiredService<ILedgerStore>());
        Assert.IsType<AzureBlobBackend>(sp.GetRequiredService<IBlobBackend>());
        Assert.IsType<NpgsqlResumeAssertionStore>(sp.GetRequiredService<IResumeAssertionStore>());
        Assert.IsType<NpgsqlOutboundPostStore>(sp.GetRequiredService<IOutboundPostStore>());
        Assert.NotNull(sp.GetRequiredService<PostgresMigrator>());
    }

    [Fact]
    public void Unknown_mode_is_rejected_and_migrations_are_embedded_in_order()
    {
        Assert.Throws<InvalidOperationException>(() => Build(new() { ["AutoDev:Mode"] = "Staging" }));
        Assert.NotEmpty(MigrationCatalog.All);
        Assert.Equal([1, 2], MigrationCatalog.All.Select(m => m.Version));
        Assert.Contains("CREATE TABLE ledger_events", MigrationCatalog.All[0].Sql);
        Assert.Equal("integration", MigrationCatalog.All[1].Name);
        Assert.Contains("ADD COLUMN actor_token", MigrationCatalog.All[1].Sql);
    }
}
