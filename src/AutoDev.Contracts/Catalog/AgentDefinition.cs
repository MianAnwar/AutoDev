using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Catalog;

/// <summary>Facts for one agent (spec Sections 5.3 and 5.5).</summary>
/// <param name="Name">The <c>gen_ai.agent.name</c>: <c>investigator</c>, <c>impact-analyst</c>, <c>reproducer</c>, <c>implementer</c>.</param>
/// <param name="EffortLadder">Effort by attempt (Implementer: medium, high, xhigh).</param>
/// <param name="SubmitTool">The terminal <c>submit_*</c> tool.</param>
/// <param name="OutputType">The artifact type the agent submits.</param>
public sealed record AgentDefinition(
    AgentKind Kind,
    string Name,
    string ActivityName,
    string TaskQueue,
    string OptionsName,
    AgentBudget Budget,
    IReadOnlyList<Effort> EffortLadder,
    SandboxMode Sandbox,
    string SubmitTool,
    string OutputType)
{
    /// <summary>The effort for 1-based <paramref name="attempt"/>; the last rung repeats.</summary>
    public Effort EffortForAttempt(int attempt) => EffortLadder[Math.Clamp(attempt, 1, EffortLadder.Count) - 1];
}
