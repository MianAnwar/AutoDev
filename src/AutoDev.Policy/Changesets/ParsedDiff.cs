namespace AutoDev.Policy.Changesets;

/// <summary>A parsed changeset.</summary>
public sealed record ParsedDiff(IReadOnlyList<DiffFile> Files)
{
    /// <summary>Added plus removed lines over every file.</summary>
    public int DiffLines => Files.Sum(f => f.ChangedLines);

    /// <summary>Every changed path (new paths; old paths of renames too).</summary>
    public IReadOnlyList<string> Paths => Files.SelectMany(f => f.OldPath is { } old && old != f.Path ? [old, f.Path] : new[] { f.Path }).Distinct().ToList();
}
