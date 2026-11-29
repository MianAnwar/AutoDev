using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Audit;

/// <summary>Ledger event class (spec Section 8.8): probe events are kept apart from case evidence.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<LedgerEventClass>))]
public enum LedgerEventClass
{
    [JsonStringEnumMemberName("case")]
    Case,
    [JsonStringEnumMemberName("probe")]
    Probe,
    [JsonStringEnumMemberName("system")]
    System,
}
