namespace AutoDev.Policy.Changesets;

/// <summary>One file of a parsed <c>git diff --binary</c> (spec Section 5.3).</summary>
public sealed class DiffFile
{
    public required string Path { get; init; }

    public string? OldPath { get; set; }

    public DiffFileKind Kind { get; set; } = DiffFileKind.Modified;

    public string? OldMode { get; set; }

    public string? NewMode { get; set; }

    public bool Binary { get; set; }

    public List<DiffLine> Added { get; } = [];

    public List<DiffLine> Removed { get; } = [];

    /// <summary>Mode 120000 on either side.</summary>
    public bool IsSymlink => OldMode == "120000" || NewMode == "120000";

    /// <summary>Mode 160000 on either side (a submodule commit).</summary>
    public bool IsGitlink => OldMode == "160000" || NewMode == "160000";

    /// <summary>An existing file whose mode changed, or a new file that is not a plain 100644 file.</summary>
    public bool HasModeChange =>
        (Kind is DiffFileKind.Modified or DiffFileKind.Renamed && OldMode is not null && NewMode is not null && OldMode != NewMode) ||
        (Kind == DiffFileKind.Added && NewMode is not null && NewMode != "100644");

    /// <summary>A Git LFS pointer was added.</summary>
    public bool IsLfsPointer => Added.Any(l => l.Text.StartsWith("version https://git-lfs.github.com/spec/", StringComparison.Ordinal));

    /// <summary>Bytes of added content (UTF-8, with line feeds): the full size of a new file, a lower bound otherwise.</summary>
    public long AddedBytes => Added.Sum(l => (long)System.Text.Encoding.UTF8.GetByteCount(l.Text) + 1);

    /// <summary>Added plus removed lines.</summary>
    public int ChangedLines => Added.Count + Removed.Count;
}
