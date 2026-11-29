using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Catalog;
using Temporalio.Activities;

namespace AutoDev.Contracts.Activities;

/// <summary>Artifact writes the workflows need (spec Sections 4.7, 6.1 and 6.4). Artifacts are write-once and content-addressed.</summary>
[ActivityInterface(TaskQueues.Integrations, ImplementingGroups.Integrations)]
public interface IArtifactActivities
{
    /// <summary>Writes the attempt's <c>manifest.json</c> (<c>case.manifest</c>), mirrored to PostgreSQL.</summary>
    [Activity(ActivityNames.WriteManifest)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.ArtifactIo), "one manifest per attempt folder; write-once")]
    Task<ArtifactRef> WriteManifestAsync(AttemptManifestRequest request);

    /// <summary>Writes the WORM <c>gate.decision</c> (refs, hashes and signed tokens only).</summary>
    [Activity(ActivityNames.WriteGateDecision)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.ArtifactIo), "content-addressed; WORM")]
    Task<ArtifactRef> WriteGateDecisionAsync(GateDecisionRecord record);

    /// <summary>Assembles <c>escalation.package</c> from partial artifacts.</summary>
    [Activity(ActivityNames.BuildEscalationPackage)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.ArtifactIo), "content-addressed")]
    Task<ArtifactRef> BuildEscalationPackageAsync(EscalationPackageRequest request);

    /// <summary>Marks downstream artifacts <c>supersededBy</c> after a re-run (never overwrites).</summary>
    [Activity(ActivityNames.MarkSuperseded)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.ArtifactIo), "setting the same supersededBy again is a no-op")]
    Task MarkSupersededAsync(SupersedeRequest request);

    /// <summary>
    /// Renders the PR body's deterministic provenance block (<c>pr.provenance</c>, Section 6.5) from facts and manifests
    /// only. No model authors it, and it is the only part of the PR body that may reference an issue.
    /// </summary>
    /// <remarks>The default body keeps implementations compiling until G2 implements it; it is never a silent fake.</remarks>
    [Activity(ActivityNames.RenderProvenance)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.ArtifactIo), "deterministic for the request; content-addressed")]
    Task<ArtifactRef> RenderProvenanceAsync(ProvenanceRequest request) =>
        throw new NotImplementedException("TODO(spec §6.5): G2 renders pr.provenance from facts and manifests");
}
