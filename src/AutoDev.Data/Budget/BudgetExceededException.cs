using AutoDev.Contracts;

namespace AutoDev.Data.Budget;

/// <summary>The reservation would exceed the case cap: non-retryable <c>BudgetExceeded</c> (the case opens a BudgetExtension gate).</summary>
public sealed class BudgetExceededException(string caseId) : Exception($"Case {caseId} budget cap reached")
{
    /// <summary>The Temporal error type the activity throws.</summary>
    public string ErrorType => ErrorTypes.BudgetExceeded;
}
