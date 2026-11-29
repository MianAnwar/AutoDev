using AutoDev.Contracts.Catalog;
using Temporalio.Activities;

namespace AutoDev.Contracts.Activities;

/// <summary>
/// The read-only and repro agents on <c>autodev.agents.explore</c> (spec Section 5.3). Each run is one heartbeating
/// activity; tools execute in the run's sandbox through <c>sandboxd</c>.
/// </summary>
[ActivityInterface(TaskQueues.AgentsExplore, ImplementingGroups.Model)]
public interface IExploreAgentActivities
{
    /// <summary>Localizes the fault with cited evidence (<c>investigation.report</c>).</summary>
    [Activity(ActivityNames.RunInvestigatorAgent)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.InvestigatorAgent), "heartbeat details point at the last checkpoint; checkpoints If-Match (agentRunId, attempt, turn)")]
    Task<AgentRunResult> RunInvestigatorAgentAsync(AgentRunInput input);

    /// <summary>Maps touchpoints, contracts, data access and risks for a feature (<c>impact.analysis</c>).</summary>
    [Activity(ActivityNames.RunImpactAnalystAgent)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.ImpactAnalystAgent), "heartbeat details point at the last checkpoint; checkpoints If-Match (agentRunId, attempt, turn)")]
    Task<AgentRunResult> RunImpactAnalystAgentAsync(AgentRunInput input);

    /// <summary>Writes a minimal failing test under <c>tests/**</c> (<c>repro.patch</c>).</summary>
    [Activity(ActivityNames.RunReproducerAgent)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.ReproducerAgent), "heartbeat details point at the last checkpoint; checkpoints If-Match (agentRunId, attempt, turn)")]
    Task<AgentRunResult> RunReproducerAgentAsync(AgentRunInput input);
}
