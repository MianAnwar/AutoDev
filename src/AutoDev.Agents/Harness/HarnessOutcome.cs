using System.Text.Json;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Model;

namespace AutoDev.Agents.Harness;

/// <summary>How a harness run ended. Budget stops, refusals and suspected injection are values, not errors.</summary>
/// <param name="Submitted">The validated input of the terminal <c>submit_*</c> call.</param>
/// <param name="Transcript">Every <c>agent.transcript</c> segment of the run, in order.</param>
/// <param name="Sandbox">The lease the run ended on: the input's, or the one a retried attempt re-acquired.</param>
public sealed record HarnessOutcome(
    AgentRunStatus Status,
    JsonElement? Submitted,
    IReadOnlyList<EvidenceRecord> Evidence,
    IReadOnlyList<string> ScopePaths,
    AgentBudgetStop? BudgetStop,
    string? RefusalCategory,
    AgentCounters Counters,
    IReadOnlyList<ArtifactRef> Transcript,
    ArtifactRef Checkpoint,
    IReadOnlyList<string> DenialReasons,
    string HandoffNotes,
    SandboxLease Sandbox);
