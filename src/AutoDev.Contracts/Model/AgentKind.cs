using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>The four bounded agents (spec Section 5.3). Facts per agent live in <c>AgentCatalog</c>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AgentKind>))]
public enum AgentKind
{
    Investigator,
    ImpactAnalyst,
    Reproducer,
    Implementer,
}
