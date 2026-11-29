using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Model;

namespace AutoDev.Agents.Harness;

/// <summary>Maps each agent's submit status (spec Section 5.3 schemas) to <see cref="AgentRunStatus"/>.</summary>
public static class SubmitStatuses
{
    /// <summary>The run status for <paramref name="status"/> submitted by <paramref name="agent"/>.</summary>
    public static AgentRunStatus For(AgentKind agent, string? status) => (agent, status) switch
    {
        (_, "incomplete") => AgentRunStatus.Incomplete,
        (_, "injection_suspected") => AgentRunStatus.InjectionSuspected,
        (AgentKind.Investigator, "localized") => AgentRunStatus.Completed,
        (AgentKind.Investigator, "not_localized") => AgentRunStatus.NotLocalized,
        (AgentKind.ImpactAnalyst, "completed") => AgentRunStatus.Completed,
        (AgentKind.Reproducer, "reproduced") => AgentRunStatus.Completed,
        (AgentKind.Reproducer, "not_reproduced") => AgentRunStatus.NotReproduced,
        (AgentKind.Implementer, "done") => AgentRunStatus.Completed,
        (AgentKind.Implementer, "blocked") => AgentRunStatus.Blocked,
        _ => AgentRunStatus.Incomplete,
    };
}
