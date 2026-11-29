namespace AutoDev.Contracts.Model;

/// <summary>Maps a failure's error type to a <see cref="ParkReason"/> (spec Sections 10.5 and 10.6).</summary>
public static class ParkReasons
{
    /// <summary>The park reason for an exhausted or non-retryable failure of <paramref name="errorType"/>.</summary>
    public static ParkReason FromErrorType(string? errorType) => errorType switch
    {
        ErrorTypes.LlmUnavailable => ParkReason.LlmUnavailable,
        ErrorTypes.SpendLimit => ParkReason.SpendLimit,
        ErrorTypes.BudgetPaused => ParkReason.BudgetPaused,
        ErrorTypes.DlpBlocked => ParkReason.DlpBlocked,
        ErrorTypes.RedactionUnavailable => ParkReason.RedactionUnavailable,
        ErrorTypes.KillSwitchEngaged => ParkReason.KillSwitchEngaged,
        _ => ParkReason.InfrastructureFault,
    };

    /// <summary>Reasons that clear automatically through a <c>Nudge</c> (Section 4.4).</summary>
    public static bool AutoResumes(this ParkReason reason) => reason is ParkReason.LlmUnavailable or ParkReason.BudgetPaused;
}
