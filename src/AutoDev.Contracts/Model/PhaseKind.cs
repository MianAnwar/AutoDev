using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>The seven phase child workflows of spec Section 4.2.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PhaseKind>))]
public enum PhaseKind
{
    Intake,
    Investigate,
    Plan,
    Implement,
    Verify,
    Publish,
    Learn,
}
