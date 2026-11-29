using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>
/// Model effort set explicitly on every call (spec Section 5.1). <see cref="XHigh"/> is verify-before-build in the C# SDK;
/// the fallback is <see cref="High"/> with the verify report as feedback (Section 4.5).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<Effort>))]
public enum Effort
{
    Low,
    Medium,
    High,
    XHigh,
}
