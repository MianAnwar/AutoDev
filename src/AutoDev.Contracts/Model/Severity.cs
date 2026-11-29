using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>Severity from <c>intake.case_brief</c> (spec Section 5.2).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<Severity>))]
public enum Severity
{
    S1,
    S2,
    S3,
    S4,
}
