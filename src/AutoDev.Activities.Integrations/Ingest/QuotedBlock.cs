namespace AutoDev.Activities.Integrations.Ingest;

/// <summary>A forwarded, quoted or pasted block inside a message (spec Sections 6.4 and 9.1).</summary>
/// <param name="Kind"><c>forwarded-email</c>, <c>quoted-reply</c> or <c>pasted-code</c>.</param>
public sealed record QuotedBlock(string Kind, int Start, int Length, int LineCount)
{
    /// <summary>The end offset (exclusive).</summary>
    public int End => Start + Length;

    /// <summary>The structural description later models see instead of the block (never quoted text).</summary>
    public string Describe(IEnumerable<string> entityTypes) =>
        $"[{Kind} block of {LineCount} lines withheld in restricted storage; contained {string.Join(", ", entityTypes.Distinct().Order(StringComparer.Ordinal))}]";
}
