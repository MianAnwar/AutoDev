using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Cases;

/// <summary>
/// The <c>RerunPhase(phase, fromAttempt, overrides, reason)</c> Update (spec Section 4.7), with a <c>VerifiedActor</c>
/// token checked against the operator role. Guidance for Plan or Implement needs a G1 delta approval first.
/// </summary>
/// <param name="ReasonCode">A stable code, never free text.</param>
/// <param name="ConfigOverride">Override mode: a new config snapshot.</param>
/// <param name="GuidanceRef">Override mode: human guidance as an inbox ref (passes <c>IngestHumanText</c>).</param>
/// <param name="NewPin">Rebase mode: a new repo pin.</param>
public sealed record RerunPhaseRequest(
    string ActorToken,
    PhaseKind Phase,
    int FromAttempt,
    RerunMode Mode,
    string ReasonCode,
    ArtifactRef? ConfigOverride = null,
    InboxRef? GuidanceRef = null,
    RepoPin? NewPin = null);
