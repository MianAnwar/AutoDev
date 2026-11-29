using AutoDev.Contracts.Activities;

namespace AutoDev.Data.Budget;

/// <summary>
/// The transactional budget and cost ledger (spec Section 10.10). Every LLM call first reserves its worst case; a
/// reservation that never commits (timeout, lost worker) is committed in full later and corrected by reconciliation.
/// </summary>
public interface IBudgetLedger
{
    /// <summary>
    /// Reserves <see cref="BudgetReservation.ReserveUsd"/>. Throws <see cref="BudgetExceededException"/> when the case cap
    /// would be exceeded and <see cref="BudgetPausedException"/> when the tenant day denies the lane. A repeated key returns the existing hold.
    /// </summary>
    Task<BudgetHold> ReserveAsync(BudgetReservation reservation, CancellationToken cancellationToken = default);

    /// <summary>Commits the actual cost, releases the rest of the reservation and writes a cost entry.</summary>
    Task CommitAsync(BudgetHold hold, UsageCost cost, DateTimeOffset now, CancellationToken cancellationToken = default);

    /// <summary>Releases a reservation that will not be used (the call never happened).</summary>
    Task ReleaseAsync(BudgetHold hold, DateTimeOffset now, CancellationToken cancellationToken = default);

    /// <summary>Commits in full every hold older than <paramref name="olderThan"/>; returns the count.</summary>
    Task<int> CommitStaleHoldsAsync(DateTimeOffset olderThan, DateTimeOffset now, CancellationToken cancellationToken = default);

    /// <summary>The case budget (created with the default cap on first use).</summary>
    Task<CaseBudget> GetCaseBudgetAsync(string tenant, string caseId, DateTimeOffset now, CancellationToken cancellationToken = default);

    /// <summary>Sets the cap from the tier or an approved extension; idempotent by event key.</summary>
    Task<CaseBudget> AdjustCaseBudgetAsync(CaseBudgetAdjustment adjustment, DateTimeOffset now, CancellationToken cancellationToken = default);

    /// <summary>The tenant's spend for <paramref name="day"/>.</summary>
    Task<TenantDailySpend> GetTenantDayAsync(string tenant, DateOnly day, CancellationToken cancellationToken = default);
}
