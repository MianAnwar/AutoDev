namespace AutoDev.Contracts.Artifacts;

/// <summary>Manifest <c>classification.dataClass</c> values (spec Sections 6.3 and 9.4).</summary>
public static class DataClasses
{
    public const string Internal = "internal";
    public const string InternalCode = "internal-code";
    /// <summary>Clinician or candidate PII replaced by tokens such as <c>[PERSON_1]</c>.</summary>
    public const string PiiTokenized = "pii-tokenized";
    /// <summary>Only ever in <c>restricted</c>.</summary>
    public const string Phi = "phi";
    /// <summary>Raw chat text in <c>restricted</c>.</summary>
    public const string RawChat = "raw-chat";
    public const string Decision = "decision";
}
