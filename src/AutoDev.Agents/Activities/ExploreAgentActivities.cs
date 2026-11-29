using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Model;

namespace AutoDev.Agents.Activities;

/// <summary><see cref="IExploreAgentActivities"/> on <c>autodev.agents.explore</c>: Investigator, ImpactAnalyst and Reproducer (spec Section 5.3).</summary>
public sealed class ExploreAgentActivities(AgentRunner runner) : IExploreAgentActivities
{
    /// <inheritdoc />
    public Task<AgentRunResult> RunInvestigatorAgentAsync(AgentRunInput input) => runner.RunAsync(AgentKind.Investigator, input);

    /// <inheritdoc />
    public Task<AgentRunResult> RunImpactAnalystAgentAsync(AgentRunInput input) => runner.RunAsync(AgentKind.ImpactAnalyst, input);

    /// <inheritdoc />
    public Task<AgentRunResult> RunReproducerAgentAsync(AgentRunInput input) => runner.RunAsync(AgentKind.Reproducer, input);
}
