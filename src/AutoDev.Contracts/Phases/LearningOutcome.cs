using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Phases;

/// <summary>Variants of <see cref="LearningOutcome"/>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<LearningOutcomeKind>))]
public enum LearningOutcomeKind
{
    Done,
    Incomplete,
}

/// <summary><c>LearningWorkflow</c> result: <c>learning.retro</c> and <c>eval.candidate</c> refs (best effort).</summary>
public sealed record LearningOutcome
{
    public required LearningOutcomeKind Kind { get; init; }

    public ArtifactRef? RetroRef { get; init; }

    public IReadOnlyList<ArtifactRef> EvalCandidateRefs { get; init; } = [];

    public decimal SpentUsd { get; init; }
}
