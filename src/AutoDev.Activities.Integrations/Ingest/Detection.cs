namespace AutoDev.Activities.Integrations.Ingest;

/// <summary>One detected span: its entity type and position in the scanned text. The value is read only to build the redaction map.</summary>
public readonly record struct Detection(string Type, int Start, int Length)
{
    /// <summary>The end offset (exclusive).</summary>
    public int End => Start + Length;
}
