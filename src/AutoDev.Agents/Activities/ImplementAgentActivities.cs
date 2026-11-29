using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Model;

namespace AutoDev.Agents.Activities;

/// <summary><see cref="IImplementAgentActivities"/> on <c>autodev.agents.implement</c>: the Implementer (spec Section 5.3).</summary>
public sealed class ImplementAgentActivities(AgentRunner runner) : IImplementAgentActivities
{
    /// <inheritdoc />
    public Task<AgentRunResult> RunImplementerAgentAsync(AgentRunInput input) => runner.RunAsync(AgentKind.Implementer, input);
}
