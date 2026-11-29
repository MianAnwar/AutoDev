using AutoDev.Contracts.Model;
using Temporalio.Exceptions;

namespace AutoDev.Contracts.Temporal;

/// <summary>
/// Reads the root error type of a child or activity failure (spec Sections 10.5 and 11.3 <c>InfrastructureFault.From</c>):
/// type names and codes only, never messages. Pure, so workflows may use it.
/// </summary>
public static class FailureClassifier
{
    /// <summary>The error type for timeouts, which have no application error type.</summary>
    public const string Timeout = "Timeout";

    /// <summary>The innermost application error type, <see cref="Timeout"/>, or the exception type name.</summary>
    public static string RootErrorType(Exception exception)
    {
        Exception? current = exception;
        string fallback = exception.GetType().Name;
        while (current is not null)
        {
            switch (current)
            {
                case ApplicationFailureException { ErrorType: { Length: > 0 } errorType }:
                    return errorType;
                case TimeoutFailureException:
                    return Timeout;
            }
            current = current.InnerException;
        }
        return fallback;
    }

    /// <summary>The park reason for <paramref name="exception"/>.</summary>
    public static ParkReason ParkReasonFor(Exception exception) => ParkReasons.FromErrorType(RootErrorType(exception));
}
