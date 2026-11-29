using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>Investigation mode (spec Section 4.2): bug, feature (skips the Reproducer and diagnosis) or shadow (L0).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<InvestigationMode>))]
public enum InvestigationMode
{
    Bug,
    Feature,
    Shadow,
}
