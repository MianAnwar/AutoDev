namespace AutoDev.Activities.FinOps;

/// <summary>Reads the billed cost of one UTC day (spec Section 10.10).</summary>
public interface IClaudeCostClient
{
    /// <summary>The billed USD for <paramref name="day"/> using <paramref name="adminKey"/>.</summary>
    Task<decimal> GetBilledUsdAsync(string adminKey, DateOnly day, CancellationToken cancellationToken = default);
}
