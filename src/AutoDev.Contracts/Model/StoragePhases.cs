namespace AutoDev.Contracts.Model;

/// <summary>The <c>{NN-phase}</c> folders of the artifact layout (spec Section 6.2), including gate and review.</summary>
public static class StoragePhases
{
    public const string Intake = "00-intake";
    public const string Investigate = "10-investigate";
    public const string Plan = "20-plan";
    public const string Gate = "30-gate";
    public const string Implement = "40-implement";
    public const string Verify = "45-verify";
    public const string Publish = "50-publish";
    public const string Review = "60-review";
    public const string Learn = "70-learn";

    /// <summary>All folders in layout order.</summary>
    public static IReadOnlyList<string> All { get; } = [Intake, Investigate, Plan, Gate, Implement, Verify, Publish, Review, Learn];

    /// <summary>True when <paramref name="folder"/> is one of the Section 6.2 folders.</summary>
    public static bool IsValid(string folder) => All.Contains(folder);
}
