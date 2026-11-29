namespace AutoDev.Activities.FinOps;

/// <summary>A failed Admin API call; <see cref="ErrorType"/> is the Temporal error type.</summary>
public sealed class CostReportException(string errorType, bool retryable) : Exception(errorType)
{
    /// <summary>The error type.</summary>
    public string ErrorType { get; } = errorType;

    /// <summary>False for authentication and request errors.</summary>
    public bool Retryable { get; } = retryable;
}
