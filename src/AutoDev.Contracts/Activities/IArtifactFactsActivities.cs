using AutoDev.Contracts.Catalog;
using Temporalio.Activities;

namespace AutoDev.Contracts.Activities;

/// <summary>
/// Reads the allowlisted, metadata-only facts a workflow needs to route on from a structured LLM-step artifact
/// (spec Sections 4.4 and 5.2): the triage kind, the duplicate verdict, a blocking critique or review, the CI triage
/// class, and the scope of a plan option expanded at the pinned SHA. Workflows do no I/O, and <c>LlmStepResult</c>
/// carries only refs, so this activity is the deterministic bridge.
/// </summary>
/// <remarks>
/// TODO(spec §5.2): G2 implements and registers it on <c>autodev.integrations</c> (moved from G1 in phase 3). Until then
/// Intake, Planning, Verification and CI triage cannot run in production.
/// </remarks>
[ActivityInterface(TaskQueues.Integrations, ImplementingGroups.Integrations)]
public interface IArtifactFactsActivities
{
    /// <summary>Reads the facts of one artifact; values are enums, numbers, IDs and repo paths, never free text.</summary>
    [Activity(ActivityNames.ReadArtifactFacts)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.ArtifactIo), "read-only; deterministic for (artifact sha256, option, pin)")]
    Task<ArtifactFacts> ReadArtifactFactsAsync(ArtifactFactsRequest request);
}
