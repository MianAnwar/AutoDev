using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;

namespace AutoDev.Workflows.Cases;

/// <summary>A closed gate plus the snapshot facts the transition needs (digest, tier, eligible approvers).</summary>
public sealed record GateOutcome(GateKind Kind, string GateId, GateResult Result, GateSpec Spec)
{
    /// <summary>The parent withdrew the gate after base drift on scoped files (Section 4.6).</summary>
    public bool WithdrawnForDrift { get; init; }

    /// <summary>The new pin after drift; the re-plan starts from it.</summary>
    public RepoPin? DriftPin { get; init; }

    /// <summary>The decisive comment or guidance after <c>IngestHumanText</c> (a redacted artifact, never text).</summary>
    public ArtifactRef? CommentRef { get; init; }

    /// <summary>The scope of an approved option other than the recommended one, expanded at the pin.</summary>
    public ArtifactFacts? OptionFacts { get; init; }

    /// <summary>The WORM <c>gate.decision</c> artifact.</summary>
    public ArtifactRef? DecisionRef { get; init; }

    /// <summary>The decisive decision, or null when the gate expired or was withdrawn.</summary>
    public GateDecision? Decisive => Result.Decisive();
}
