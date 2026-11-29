using Temporalio.Exceptions;

namespace AutoDev.Observability;

/// <summary>Stable error codes for exceptions: the only exception detail besides the type that telemetry exports (spec Section 7.3).</summary>
public static class ErrorCodes
{
    /// <summary>The <see cref="Exception.Data"/> key a component may set to give an exception a stable code.</summary>
    public const string DataKey = "autodev.error_code";

    /// <summary>The Temporal error type, an explicit code in <see cref="Exception.Data"/>, or the exception type name.</summary>
    public static string For(Exception exception) => exception switch
    {
        ApplicationFailureException { ErrorType: { Length: > 0 } errorType } => errorType,
        _ when exception.Data[DataKey] is string { Length: > 0 } code => code,
        _ => exception.GetType().Name,
    };
}
