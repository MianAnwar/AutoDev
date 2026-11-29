using AutoDev.Contracts.Catalog;
using Temporalio.Activities;

namespace AutoDev.Contracts.Activities;

/// <summary>The Implementer on <c>autodev.agents.implement</c> (spec Section 5.3): applies the approved option and nothing else.</summary>
[ActivityInterface(TaskQueues.AgentsImplement, ImplementingGroups.Model)]
public interface IImplementAgentActivities
{
    /// <summary>Edit-build-test loop in a writable sandbox; ends through <c>submit_change</c> or <c>request_scope_change</c>.</summary>
    [Activity(ActivityNames.RunImplementerAgent)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.ImplementerAgent), "heartbeat details point at the last checkpoint; checkpoints If-Match (agentRunId, attempt, turn)")]
    Task<AgentRunResult> RunImplementerAgentAsync(AgentRunInput input);
}
