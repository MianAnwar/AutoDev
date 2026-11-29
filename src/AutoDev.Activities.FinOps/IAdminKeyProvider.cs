namespace AutoDev.Activities.FinOps;

/// <summary>Reads the Claude Admin API key of a tenant (spec Sections 9.1 and 10.10: separate vault, PIM-gated).</summary>
public interface IAdminKeyProvider
{
    /// <summary>The key; callers ledger every use and never log, persist or return it.</summary>
    Task<string> GetAsync(string tenant, CancellationToken cancellationToken = default);
}
