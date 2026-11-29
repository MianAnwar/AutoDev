namespace AutoDev.Activities.GitHubWriter.Changesets;

/// <summary>What a file patch does.</summary>
public enum FileChangeKind
{
    Modify,
    Add,
    Delete,
}

/// <summary>One line of a hunk: <c>' '</c> context, <c>'-'</c> removed or <c>'+'</c> added.</summary>
/// <param name="NoNewlineAtEnd">Followed by <c>\ No newline at end of file</c>.</param>
public readonly record struct HunkLine(char Op, string Text, bool NoNewlineAtEnd);

/// <summary>A hunk <c>@@ -oldStart,oldCount +newStart,newCount @@</c>.</summary>
public sealed record Hunk(int OldStart, int OldCount, int NewStart, int NewCount, IReadOnlyList<HunkLine> Lines);

/// <summary>The patch of one file in an <c>impl.changeset</c>.</summary>
/// <param name="Mode">The git file mode of the result, <c>100644</c> or <c>100755</c>.</param>
public sealed record FilePatch(string Path, FileChangeKind Kind, string Mode, IReadOnlyList<Hunk> Hunks);
