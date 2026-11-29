using AutoDev.Observability;
using Microsoft.Extensions.Logging;

namespace AutoDev.Workflows.Phases;

/// <summary>
/// Source-generated log messages of the phase workflows (event IDs from <see cref="LogEvents"/>, spec Section 7.3). Phases log
/// through <c>Workflow.Logger</c>, which suppresses output during replay. Structured fields only: IDs and codes, never text.
/// </summary>
internal static partial class PhaseLog
{
    [LoggerMessage(EventId = LogEvents.Workflows.ScreenFailedClosed, EventName = LogEventNames.IntakeScreenFailedClosed, Level = LogLevel.Warning,
        Message = "Content screen of case {CaseId} failed closed ({Reason}; texts withheld: {Withheld})")]
    public static partial void ScreenFailedClosed(this ILogger logger, string caseId, string reason, bool withheld);
}
