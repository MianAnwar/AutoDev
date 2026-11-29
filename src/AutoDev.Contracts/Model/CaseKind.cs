using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>The <c>kind</c> field of <c>intake.case_brief</c> (spec Section 5.2).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CaseKind>))]
public enum CaseKind
{
    Bug,
    Feature,
    Question,
    Other,
}
