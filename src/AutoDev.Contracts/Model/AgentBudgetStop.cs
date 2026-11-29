using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>The cap that ended an agent run (spec Section 5.3; metric label <c>budget</c> in Section 7.4).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AgentBudgetStop>))]
public enum AgentBudgetStop
{
    ToolCalls,
    InputTokens,
    WallClock,
    Usd,
    /// <summary>Above 600K context tokens.</summary>
    Context,
}
