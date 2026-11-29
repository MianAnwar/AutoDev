namespace AutoDev.Activities.LlmSteps.Config;

/// <summary>A length or range rule enforced in code (spec Section 5.1: schemas carry types only).</summary>
public sealed class FieldLimit
{
    public int? MinItems { get; set; }

    public int? MaxItems { get; set; }

    public int? MaxLength { get; set; }

    public double? Min { get; set; }

    public double? Max { get; set; }
}
