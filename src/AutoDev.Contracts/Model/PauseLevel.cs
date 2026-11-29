using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>Kill-switch levels (spec Section 8.7) plus an operator pause. Resume from K2 and above is two-person.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PauseLevel>))]
public enum PauseLevel
{
    Operator,
    K1,
    K2,
    K3,
    K4,
}
