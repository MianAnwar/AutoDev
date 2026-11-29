using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Cases;

/// <summary>The <c>CaseWorkflow</c> result: <c>CaseOutcome{terminalState, prRef?, artifactRefs[]}</c> (spec Section 4.2).</summary>
public sealed record CaseOutcome(string CaseId, CaseStateName TerminalState, PrRef? Pr, IReadOnlyList<ArtifactRef> ArtifactRefs, decimal SpentUsd = 0);
