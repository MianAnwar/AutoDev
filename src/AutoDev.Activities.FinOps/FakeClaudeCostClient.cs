using System.Collections.Concurrent;

namespace AutoDev.Activities.FinOps;

/// <summary>A cost client for Local mode and tests: billed amounts are set per day.</summary>
public sealed class FakeClaudeCostClient : IClaudeCostClient
{
    /// <summary>Billed USD per day (0 when unset).</summary>
    public ConcurrentDictionary<DateOnly, decimal> Billed { get; } = new();

    /// <inheritdoc />
    public Task<decimal> GetBilledUsdAsync(string adminKey, DateOnly day, CancellationToken cancellationToken = default) =>
        Task.FromResult(Billed.GetValueOrDefault(day));
}
