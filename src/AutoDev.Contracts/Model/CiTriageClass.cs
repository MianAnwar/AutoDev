using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>The <c>class</c> of <c>ci.triage</c> (spec Section 5.2).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CiTriageClass>))]
public enum CiTriageClass
{
    Flaky,
    Infrastructure,
    CausedByChange,
    PreExisting,
}
