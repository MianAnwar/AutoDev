namespace AutoDev.Agents.Harness;

/// <summary>
/// The no-progress detector (spec Section 5.3): the same failing test set 8 times in a row, or the same execute call
/// 3 times without a workspace change in between, ends the run as <c>Blocked</c>. Its state is checkpointed.
/// </summary>
public sealed class NoProgressDetector
{
    public const int SameFailingSetLimit = 8;
    public const int SameCommandLimit = 3;

    public Dictionary<string, int> Repeats { get; set; } = new(StringComparer.Ordinal);

    public string? LastFailingSet { get; set; }

    public int SameFailingRuns { get; set; }

    public int WorkspaceVersion { get; set; }

    /// <summary>Records a workspace change; repeating a command after a change is progress.</summary>
    public void WorkspaceChanged() => WorkspaceVersion++;

    /// <summary>Records an execute call; true when it is the third identical call on an unchanged workspace.</summary>
    public bool Executed(string tool, string canonicalInput)
    {
        string key = $"{tool}|{canonicalInput}|v{WorkspaceVersion}";
        Repeats[key] = Repeats.GetValueOrDefault(key) + 1;
        return Repeats[key] >= SameCommandLimit;
    }

    /// <summary>Records a test run; true when the same non-empty failing set was seen 8 times in a row.</summary>
    public bool TestsRan(IReadOnlyList<string> failing)
    {
        string set = string.Join('|', failing);
        SameFailingRuns = failing.Count > 0 && set == LastFailingSet ? SameFailingRuns + 1 : failing.Count > 0 ? 1 : 0;
        LastFailingSet = set;
        return SameFailingRuns >= SameFailingSetLimit;
    }
}
