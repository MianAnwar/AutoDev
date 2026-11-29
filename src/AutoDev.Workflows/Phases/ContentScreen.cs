using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Temporal;
using Temporalio.Exceptions;

namespace AutoDev.Workflows.Phases;

/// <summary>
/// What one <c>content-safety-screen</c> run means for the redacted texts it screened (spec Sections 2.3 row 6, 5.2, 6.4
/// and 9.1; review findings HYG-3 and HYG-4). It fails closed:
/// <list type="bullet">
/// <item>Only the screen's <c>intake.screened</c> outputs (quarantined spans removed by exact match) may reach a model,
/// never the <c>intake.redacted</c> inputs.</item>
/// <item>A refused or failed screen, or a missing screened output, withholds every text it screened: the whole message is
/// quarantined.</item>
/// <item>The case is injection-flagged when the screen withheld anything, wrote no flags or a quarantine, the flags raise
/// risk (<c>injection</c> or a positive <c>riskDelta</c>), or the deterministic heuristics matched.</item>
/// </list>
/// Pure workflow code: <see cref="PhaseRun.ScreenAsync"/> runs the step and reads the flags.
/// </summary>
public static class ContentScreen
{
    /// <summary>
    /// Error types that mean the screen could not judge this content (its output or input), not that the infrastructure is
    /// down. Other failures propagate and park the case, which also keeps every text from a model (Section 10.5).
    /// </summary>
    public static IReadOnlyList<string> ContentFailures { get; } =
        [ErrorTypes.SchemaInvalid, ErrorTypes.BadRequest, ErrorTypes.AnthropicContentTooLarge, ErrorTypes.AnthropicUnprocessableEntity];

    /// <summary>True when <paramref name="exception"/> is a screen failure that quarantines the whole message.</summary>
    public static bool IsContentFailure(Exception exception) => exception is ActivityFailureException
        && !TemporalException.IsCanceledException(exception) && ContentFailures.Contains(FailureClassifier.RootErrorType(exception));

    /// <summary>True when the flags themselves raise risk.</summary>
    public static bool RaisesRisk(ArtifactFacts flags) => flags.Flag(FactKeys.Injection) || flags.Number(FactKeys.RiskDelta) > 0;

    /// <summary>
    /// The verdict of <paramref name="screen"/> (null when the step failed, see <see cref="IsContentFailure"/>) over the
    /// redacted <paramref name="inputs"/>. The screen writes one <c>intake.screened</c> per input, in input order; the refs carry
    /// no lineage, so a count that does not match withholds them all.
    /// </summary>
    public static ScreenVerdict Assess(LlmStepResult? screen, IReadOnlyList<ArtifactRef> inputs, bool heuristicsFlagged = false)
    {
        if (screen is null) return ScreenVerdict.WithheldAll(ScreenVerdict.Failed);
        if (screen.Status == LlmStepStatus.Refused) return ScreenVerdict.WithheldAll(ScreenVerdict.Refused);
        ArtifactRef? flags = PhaseRun.Output(screen, ArtifactTypes.IntakeSafetyFlags);
        ArtifactRef? quarantine = PhaseRun.Output(screen, ArtifactTypes.IntakeQuarantine);
        IReadOnlyList<ArtifactRef> screened = PhaseRun.Outputs(screen, ArtifactTypes.IntakeScreened);
        if (screened.Count != inputs.Count) return ScreenVerdict.WithheldAll(ScreenVerdict.ScreenedMissing) with { FlagsRef = flags, QuarantineRef = quarantine };
        string? reason = flags is null ? ScreenVerdict.FlagsMissing
            : quarantine is not null ? ScreenVerdict.Quarantined
            : heuristicsFlagged ? ScreenVerdict.Heuristics
            : null;
        return new ScreenVerdict(flags, quarantine, screened, false, reason);
    }
}
