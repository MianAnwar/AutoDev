using Anthropic.Models.Messages;
using AutoDev.Activities.LlmSteps.Config;
using AutoDev.Agents.Pep;
using AutoDev.Contracts.Activities;

namespace AutoDev.Agents.Harness;

/// <summary>Everything one harness run needs; built by the agent runner from the activity input and config.</summary>
/// <param name="SystemText">Trusted configuration only: charter, agent prompt and the repo guide from <c>autodev-config</c>.</param>
/// <param name="Tools">Sorted and fixed for the run, so the cached prefix never changes.</param>
/// <param name="FirstTurnContent">Spotlighted case artifacts, feedback, hand-off notes and the task statement.</param>
public sealed record HarnessRequest(
    AgentRunInput Input,
    int Attempt,
    AgentBundle Bundle,
    string SystemText,
    List<ToolUnion> Tools,
    List<ContentBlockParam> FirstTurnContent,
    long FirstTurnChars,
    AgentBudget Budget,
    PepContext Pep,
    TimeSpan HeartbeatEvery);
