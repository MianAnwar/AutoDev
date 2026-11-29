using AutoDev.Contracts;
using AutoDev.Contracts.Cases;

namespace AutoDev.Workflows.Cases;

/// <summary>An accepted <c>RerunPhase</c> Update, with its guidance already through <c>IngestHumanText</c> (Section 4.7).</summary>
public sealed record RerunRequested(RerunPhaseRequest Request, ArtifactRef? GuidanceRef);
