using AutoDev.Contracts;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Temporal;

namespace AutoDev.Workflows.Cases;

/// <summary>
/// A child or activity failed after its retries, or non-retryably (spec Sections 10.5 and 11.3). Only the error type is
/// kept, never the message. A per-case cap failure (<c>BudgetExceeded</c>) is a budget wait, not a park.
/// </summary>
public sealed record InfrastructureFault(string ErrorType, ParkReason Reason)
{
    /// <summary>True when the fault is the per-case cap (spent plus the step's reservation exceeds the cap).</summary>
    public bool IsCaseBudget => ErrorType == ErrorTypes.BudgetExceeded;

    /// <summary>Classifies <paramref name="exception"/> by its root error type.</summary>
    public static InfrastructureFault From(Exception exception)
    {
        string type = FailureClassifier.RootErrorType(exception);
        return new InfrastructureFault(type, ParkReasons.FromErrorType(type));
    }
}
