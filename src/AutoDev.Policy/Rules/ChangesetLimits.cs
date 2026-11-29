namespace AutoDev.Policy.Rules;

/// <summary>Hard limits <c>ValidateChangeset</c> applies whatever the tier (spec Section 5.3).</summary>
public sealed class ChangesetLimits
{
    /// <summary>Files over 256 KB are rejected.</summary>
    public long MaxFileBytes { get; set; } = 256 * 1024;

    public int MaxDiffLines { get; set; } = 2_000;

    public int MaxFilesChanged { get; set; } = 60;
}
