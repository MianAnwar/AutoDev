using Azure.Core;
using Azure.Identity;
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
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Npgsql;

namespace AutoDev.Data;

/// <summary>DI registration for AutoDev persistence (scaffold convention <c>AddAutoDev&lt;Area&gt;</c>).</summary>
public static class DataServiceCollectionExtensions
{
    /// <summary>The Entra ID scope for Azure Database for PostgreSQL tokens.</summary>
    public const string PostgresTokenScope = "https://ossrdbms-aad.database.windows.net/.default";

    /// <summary>
    /// Registers every repository and the artifact store. <c>AutoDev:Mode</c> = Local registers in-memory stores (and the
    /// in-memory artifact store) unless <c>AutoDev:Data:Store</c> or <c>AutoDev:Artifacts:Store</c> say otherwise;
    /// Production registers PostgreSQL and Azure Blob and fails start-up when their settings are missing.
    /// </summary>
    public static IServiceCollection AddAutoDevData(this IServiceCollection services, IConfiguration config)
    {
        string mode = config["AutoDev:Mode"] ?? AutoDevModes.Local;
        bool production = string.Equals(mode, AutoDevModes.Production, StringComparison.OrdinalIgnoreCase);
        if (!production && !string.Equals(mode, AutoDevModes.Local, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"AutoDev:Mode must be {AutoDevModes.Local} or {AutoDevModes.Production}");

        string dataStore = config[$"{DataOptions.Section}:Store"] ?? (production ? "Postgres" : "InMemory");
        string artifactStore = config[$"{ArtifactStoreOptions.Section}:Store"] ?? (production ? "AzureBlob" : "InMemory");

        services.AddOptions<DataOptions>().Bind(config.GetSection(DataOptions.Section))
            .Validate(o => o.DefaultCaseCapUsd > 0 && o.DefaultTenantDailyBudgetUsd >= 0, "AutoDev:Data budgets must be positive")
            .Validate(o => dataStore != "Postgres" || !string.IsNullOrWhiteSpace(o.ConnectionString), "AutoDev:Data:ConnectionString is required for Postgres")
            .Validate(o => !production || o.UseEntraAuth, "Production authenticates to PostgreSQL with Entra ID (AutoDev:Data:UseEntraAuth)")
            .ValidateOnStart();
        services.AddOptions<ArtifactStoreOptions>().Bind(config.GetSection(ArtifactStoreOptions.Section))
            .Validate(o => artifactStore != "AzureBlob" || o.Accounts.Count > 0, "AutoDev:Artifacts:Accounts is required for AzureBlob")
            .Validate(o => artifactStore != "FileSystem" || !string.IsNullOrWhiteSpace(o.LocalRoot), "AutoDev:Artifacts:LocalRoot is required for FileSystem")
            .Validate(o => !string.IsNullOrWhiteSpace(o.Environment) && !o.Environment.Contains('/'), "AutoDev:Artifacts:Environment is invalid")
            .ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);

        switch (dataStore)
        {
            case "InMemory":
                AddInMemoryStores(services);
                break;
            case "Postgres":
                AddPostgresStores(services, production, config.GetValue<bool>($"{DataOptions.Section}:MigrateOnStart"));
                break;
            default:
                throw new InvalidOperationException($"Unknown AutoDev:Data:Store {dataStore}");
        }

        switch (artifactStore)
        {
            case "InMemory":
                services.TryAddSingleton<IBlobBackend, InMemoryBlobBackend>();
                break;
            case "FileSystem":
                services.TryAddSingleton<IBlobBackend>(sp => new FileSystemBlobBackend(sp.GetRequiredService<IOptions<ArtifactStoreOptions>>().Value.LocalRoot!));
                break;
            case "AzureBlob":
                services.TryAddSingleton<TokenCredential>(_ => new DefaultAzureCredential());
                services.TryAddSingleton<IBlobBackend, AzureBlobBackend>();
                break;
            default:
                throw new InvalidOperationException($"Unknown AutoDev:Artifacts:Store {artifactStore}");
        }
        services.TryAddSingleton<IArtifactStore, ArtifactStore>();
        services.TryAddSingleton<LedgerAnchorService>();
        return services;
    }

    private static void AddInMemoryStores(IServiceCollection services)
    {
        services.TryAddSingleton<IInboxStore, InMemoryInboxStore>();
        services.TryAddSingleton<IOutboxStore, InMemoryOutboxStore>();
        services.TryAddSingleton<ICaseThreadStore, InMemoryCaseThreadStore>();
        services.TryAddSingleton<ICaseReadModel, InMemoryCaseReadModel>();
        services.TryAddSingleton<IIdempotencyStore, InMemoryIdempotencyStore>();
        services.TryAddSingleton<ILedgerStore, InMemoryLedgerStore>();
        services.TryAddSingleton<ICaseTransitionRecorder, InMemoryCaseTransitionRecorder>();
        services.TryAddSingleton<IBudgetLedger, InMemoryBudgetLedger>();
        services.TryAddSingleton<IKillSwitchStore, InMemoryKillSwitchStore>();
        services.TryAddSingleton<IResumeAssertionStore, InMemoryResumeAssertionStore>();
        services.TryAddSingleton<ICheckpointStore, InMemoryCheckpointStore>();
        services.TryAddSingleton<IArtifactIndex, InMemoryArtifactIndex>();
        services.TryAddSingleton<IOutboundPostStore, InMemoryOutboundPostStore>();
    }

    private static void AddPostgresStores(IServiceCollection services, bool production, bool migrateOnStart)
    {
        services.TryAddSingleton(sp =>
        {
            DataOptions options = sp.GetRequiredService<IOptions<DataOptions>>().Value;
            var builder = new NpgsqlDataSourceBuilder(options.ConnectionString);
            if (options.UseEntraAuth)
            {
                TokenCredential credential = sp.GetService<TokenCredential>() ?? new DefaultAzureCredential();
                builder.UsePeriodicPasswordProvider(
                    async (_, ct) => (await credential.GetTokenAsync(new TokenRequestContext([PostgresTokenScope]), ct)).Token,
                    TimeSpan.FromMinutes(50), TimeSpan.FromSeconds(10));
            }
            return builder.Build();
        });
        if (production) services.TryAddSingleton<TokenCredential>(_ => new DefaultAzureCredential());
        services.TryAddSingleton<IInboxStore, NpgsqlInboxStore>();
        services.TryAddSingleton<IOutboxStore, NpgsqlOutboxStore>();
        services.TryAddSingleton<ICaseThreadStore, NpgsqlCaseThreadStore>();
        services.TryAddSingleton<ICaseReadModel, NpgsqlCaseReadModel>();
        services.TryAddSingleton<IIdempotencyStore, NpgsqlIdempotencyStore>();
        services.TryAddSingleton<ILedgerStore, NpgsqlLedgerStore>();
        services.TryAddSingleton<ICaseTransitionRecorder, NpgsqlCaseTransitionRecorder>();
        services.TryAddSingleton<IBudgetLedger, NpgsqlBudgetLedger>();
        services.TryAddSingleton<IKillSwitchStore, NpgsqlKillSwitchStore>();
        services.TryAddSingleton<IResumeAssertionStore, NpgsqlResumeAssertionStore>();
        services.TryAddSingleton<ICheckpointStore, NpgsqlCheckpointStore>();
        services.TryAddSingleton<IArtifactIndex, NpgsqlArtifactIndex>();
        services.TryAddSingleton<IOutboundPostStore, NpgsqlOutboundPostStore>();
        services.TryAddSingleton<PostgresMigrator>();
        if (migrateOnStart) services.AddHostedService<MigrationHostedService>();
    }
}
