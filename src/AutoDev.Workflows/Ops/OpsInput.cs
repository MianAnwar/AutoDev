namespace AutoDev.Workflows.Ops;

/// <summary>The input every operations workflow takes from its Temporal Schedule: the tenant it sweeps.</summary>
/// <param name="DryRun">Retention only: report what would be purged without purging.</param>
public sealed record OpsInput(string Tenant, bool DryRun = false);
