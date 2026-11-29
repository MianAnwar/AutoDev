using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>Change classes for autonomy and self-approval rules (spec Sections 8.3 and 8.4).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ChangeClass>))]
public enum ChangeClass
{
    /// <summary>Any change outside the pre-approved classes.</summary>
    General,
    /// <summary>Pre-approved; the requester may approve.</summary>
    DocsOnly,
    /// <summary>Pre-approved; the requester may approve.</summary>
    TestsOnly,
    AnalyzerFix,
    PatchDependencyBump,
}
