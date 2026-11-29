using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>Kill-switch scopes (spec Section 8.7): global, or by tenant, repo, chat channel, agent version or model.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<KillSwitchScopeKind>))]
public enum KillSwitchScopeKind
{
    Global,
    Tenant,
    Repo,
    Channel,
    AgentVersion,
    Model,
}
