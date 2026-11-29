namespace AutoDev.Data;

/// <summary>Options bound from <c>AutoDev:Data</c>.</summary>
public sealed class DataOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:Data";

    /// <summary><c>InMemory</c> or <c>Postgres</c>. Defaults by mode: Local is InMemory, Production is Postgres.</summary>
    public string? Store { get; set; }

    /// <summary>Npgsql connection string without a password; Production authenticates with Entra ID tokens.</summary>
    public string? ConnectionString { get; set; }

    /// <summary>Use an Entra ID access token as the PostgreSQL password (Azure Database for PostgreSQL). On in Production.</summary>
    public bool UseEntraAuth { get; set; }

    /// <summary>Run embedded migrations at host start (under the advisory lock).</summary>
    public bool MigrateOnStart { get; set; }

    /// <summary>The case cap before a tier is assigned (Section 10.10 lowest tier cap).</summary>
    public decimal DefaultCaseCapUsd { get; set; } = 25m;

    /// <summary>Tenant daily budgets (Section 10.10: ssi-core $600, ssi-secondary $150).</summary>
    public Dictionary<string, decimal> TenantDailyBudgetsUsd { get; set; } = new(StringComparer.Ordinal)
    {
        ["ssi-core"] = 600m,
        ["ssi-secondary"] = 150m,
    };

    /// <summary>Daily budget for a tenant missing from <see cref="TenantDailyBudgetsUsd"/>.</summary>
    public decimal DefaultTenantDailyBudgetUsd { get; set; } = 150m;
}
