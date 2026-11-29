using AutoDev.Contracts;

namespace AutoDev.Data.Budget;

/// <summary>The tenant daily budget denies the lane: non-retryable <c>BudgetPaused</c> (the case parks until midnight or an extension).</summary>
public sealed class BudgetPausedException(string tenant) : Exception($"Tenant {tenant} daily budget exhausted for this lane")
{
    /// <summary>The Temporal error type the activity throws.</summary>
    public string ErrorType => ErrorTypes.BudgetPaused;
}
