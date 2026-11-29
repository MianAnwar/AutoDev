using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>Log and ledger actor kind (spec Sections 7.3 and 8.8).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ActorKind>))]
public enum ActorKind
{
    [JsonStringEnumMemberName("system")]
    System,
    [JsonStringEnumMemberName("agent")]
    Agent,
    [JsonStringEnumMemberName("human")]
    Human,
}
