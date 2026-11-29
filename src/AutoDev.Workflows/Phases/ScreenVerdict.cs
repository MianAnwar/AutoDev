using AutoDev.Contracts;

namespace AutoDev.Workflows.Phases;

/// <summary>The outcome of <see cref="ContentScreen.Assess"/>.</summary>
/// <param name="FlagsRef"><c>intake.safety_flags</c>; null when the screen refused or failed.</param>
/// <param name="QuarantineRef"><c>intake.quarantine</c> when the screen quoted spans (never a model input).</param>
/// <param name="Screened">The model-safe texts, one per screened input; empty when <paramref name="Withheld"/>.</param>
/// <param name="Withheld">Every screened text is quarantined whole: nothing of it may reach a model.</param>
/// <param name="Reason">Why the case is injection-flagged (a stable code); null when the screen passed clean.</param>
public sealed record ScreenVerdict(ArtifactRef? FlagsRef, ArtifactRef? QuarantineRef, IReadOnlyList<ArtifactRef> Screened, bool Withheld, string? Reason)
{
    public const string Failed = "screen_failed", Refused = "screen_refused", ScreenedMissing = "screened_missing", FlagsMissing = "flags_missing",
        Quarantined = "quarantined", Heuristics = "heuristics", FlagsRaiseRisk = "flags_raise_risk", FlagsUnreadable = "flags_unreadable";

    /// <summary>The case is injection-flagged: the tier rises by one and approvers acknowledge the quarantine.</summary>
    public bool Flagged => Reason is not null;

    /// <summary>What a model may read: the screened texts and the flags.</summary>
    public IReadOnlyList<ArtifactRef> ModelInputs => [.. Screened, .. new[] { FlagsRef }.OfType<ArtifactRef>()];

    internal static ScreenVerdict WithheldAll(string reason) => new(null, null, [], true, reason);
}
