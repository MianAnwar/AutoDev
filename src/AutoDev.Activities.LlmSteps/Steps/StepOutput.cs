using AutoDev.Contracts;
using AutoDev.Contracts.Artifacts;

namespace AutoDev.Activities.LlmSteps.Steps;

/// <summary>The artifacts a step writes (primary first) and any semantic violations (JSON paths only).</summary>
public sealed record StepOutput(IReadOnlyList<StepArtifact> Artifacts, IReadOnlyList<string> Violations);

/// <summary>One artifact a step writes.</summary>
/// <param name="DataClass">The manifest data class; the default suits model-written step output.</param>
/// <param name="Redaction">The manifest redaction state.</param>
/// <param name="Inputs">The lineage inputs when narrower than the step's inputs (for example one screened message).</param>
public sealed record StepArtifact(string Type, byte[] Content, string DataClass = DataClasses.Internal, string Redaction = "n/a",
    IReadOnlyList<ArtifactRef>? Inputs = null);
