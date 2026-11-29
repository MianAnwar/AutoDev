using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AutoDev.Activities.GitHubWriter.Changesets;

/// <summary>
/// Parses the <c>git diff</c> output stored as <c>impl.changeset</c> (spec Sections 5.3 and 9.1) and applies it strictly:
/// every context and removed line must match the parent byte for byte, so the pushed head tree is exactly the base tree
/// plus the changeset. Renames, mode changes, binary and submodule patches are refused (<c>ValidateChangeset</c> rejects
/// them earlier; this is the second line).
/// </summary>
public static partial class UnifiedDiff
{
    /// <summary>Parses every file patch in <paramref name="diff"/>.</summary>
    public static IReadOnlyList<FilePatch> Parse(string diff)
    {
        var patches = new List<FilePatch>();
        string[] lines = diff.Split('\n');
        int i = 0;
        while (i < lines.Length)
        {
            if (!lines[i].StartsWith("diff --git ", StringComparison.Ordinal))
            {
                if (lines[i].Length > 0) throw new ChangesetException("malformed");
                i++;
                continue;
            }
            patches.Add(ParseFile(lines, ref i));
        }
        if (patches.Count == 0) throw new ChangesetException("malformed");
        if (patches.Select(p => p.Path).Distinct(StringComparer.Ordinal).Count() != patches.Count) throw new ChangesetException("malformed");
        return patches;
    }

    /// <summary>Applies <paramref name="patch"/> to <paramref name="original"/> (null when the file does not exist); null means deleted.</summary>
    public static byte[]? Apply(FilePatch patch, byte[]? original)
    {
        switch (patch.Kind)
        {
            case FileChangeKind.Add:
                if (original is not null) throw new ChangesetException("file_exists");
                return Encoding.UTF8.GetBytes(Render(patch.Hunks.SelectMany(h => h.Lines).Where(l => l.Op == '+').ToList()));
            case FileChangeKind.Delete:
                if (original is null) throw new ChangesetException("file_missing");
                string expected = Render(patch.Hunks.SelectMany(h => h.Lines).Where(l => l.Op == '-').ToList());
                if (!original.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(expected))) throw new ChangesetException("context_mismatch");
                return null;
            default:
                if (original is null) throw new ChangesetException("file_missing");
                return Encoding.UTF8.GetBytes(ApplyHunks(patch.Hunks, Encoding.UTF8.GetString(original)));
        }
    }

    private static FilePatch ParseFile(string[] lines, ref int i)
    {
        Match header = DiffHeader().Match(lines[i]);
        if (!header.Success || header.Groups[1].Value != header.Groups[2].Value) throw new ChangesetException("unsupported_change");
        string path = header.Groups[1].Value;
        if (path.Length == 0 || path.StartsWith('/') || path.Split('/').Any(s => s is "" or "." or "..")) throw new ChangesetException("malformed");
        i++;

        var kind = FileChangeKind.Modify;
        string mode = "100644";
        for (; i < lines.Length && !lines[i].StartsWith("@@", StringComparison.Ordinal) && !lines[i].StartsWith("diff --git ", StringComparison.Ordinal); i++)
        {
            string line = lines[i];
            if (line.StartsWith("new file mode ", StringComparison.Ordinal)) (kind, mode) = (FileChangeKind.Add, CheckMode(line[14..]));
            else if (line.StartsWith("deleted file mode ", StringComparison.Ordinal)) (kind, mode) = (FileChangeKind.Delete, CheckMode(line[18..]));
            else if (line.StartsWith("index ", StringComparison.Ordinal))
            {
                int space = line.LastIndexOf(' ');
                if (space > 6) mode = CheckMode(line[(space + 1)..]);
            }
            else if (line.StartsWith("--- ", StringComparison.Ordinal) || line.StartsWith("+++ ", StringComparison.Ordinal)) continue;
            else throw new ChangesetException("unsupported_change");   // rename, copy, old/new mode, binary, similarity
        }

        var hunks = new List<Hunk>();
        while (i < lines.Length && lines[i].StartsWith("@@", StringComparison.Ordinal)) hunks.Add(ParseHunk(lines, ref i));
        if (hunks.Count == 0) throw new ChangesetException("unsupported_change");
        return new FilePatch(path, kind, mode, hunks);
    }

    private static Hunk ParseHunk(string[] lines, ref int i)
    {
        Match m = HunkHeader().Match(lines[i]);
        if (!m.Success) throw new ChangesetException("malformed");
        int oldStart = Int(m.Groups[1].Value), oldCount = m.Groups[2].Success ? Int(m.Groups[2].Value) : 1;
        int newStart = Int(m.Groups[3].Value), newCount = m.Groups[4].Success ? Int(m.Groups[4].Value) : 1;
        i++;

        var body = new List<HunkLine>();
        int seenOld = 0, seenNew = 0;
        while (i < lines.Length && (seenOld < oldCount || seenNew < newCount))
        {
            string line = lines[i];
            if (line.Length == 0) throw new ChangesetException("malformed");
            char op = line[0];
            if (op is not (' ' or '-' or '+')) throw new ChangesetException("malformed");
            if (op != '+') seenOld++;
            if (op != '-') seenNew++;
            i++;
            bool noNewline = i < lines.Length && lines[i].StartsWith('\\');
            if (noNewline) i++;
            body.Add(new HunkLine(op, line[1..], noNewline));
        }
        if (seenOld != oldCount || seenNew != newCount) throw new ChangesetException("malformed");
        return new Hunk(oldStart, oldCount, newStart, newCount, body);
    }

    private static string ApplyHunks(IReadOnlyList<Hunk> hunks, string original)
    {
        bool endsWithNewline = original.EndsWith('\n');
        List<string> source = [.. (endsWithNewline ? original[..^1] : original).Split('\n')];
        if (original.Length == 0) source.Clear();

        var output = new List<HunkLine>();
        int next = 0;
        foreach (Hunk hunk in hunks)
        {
            int start = hunk.OldCount == 0 ? hunk.OldStart : hunk.OldStart - 1;
            if (start < next || start > source.Count) throw new ChangesetException("context_mismatch");
            for (; next < start; next++) output.Add(new HunkLine(' ', source[next], false));
            foreach (HunkLine line in hunk.Lines)
            {
                if (line.Op == '+')
                {
                    output.Add(line);
                    continue;
                }
                if (next >= source.Count || source[next] != line.Text) throw new ChangesetException("context_mismatch");
                bool sourceLineIsLast = next == source.Count - 1;
                if (line.NoNewlineAtEnd != (sourceLineIsLast && !endsWithNewline)) throw new ChangesetException("context_mismatch");
                next++;
                if (line.Op == ' ') output.Add(line);
            }
        }
        // Lines after the last hunk keep the original ending; a hunk that reaches the end carries its own markers.
        for (; next < source.Count; next++) output.Add(new HunkLine(' ', source[next], next == source.Count - 1 && !endsWithNewline));
        return Render(output);
    }

    // Lines joined by '\n'; the last one has a newline unless it carries "\ No newline at end of file".
    private static string Render(IReadOnlyList<HunkLine> lines)
    {
        var text = new StringBuilder();
        foreach (HunkLine line in lines)
        {
            text.Append(line.Text);
            if (!line.NoNewlineAtEnd) text.Append('\n');
        }
        return text.ToString();
    }

    private static string CheckMode(string mode) => mode is "100644" or "100755" ? mode : throw new ChangesetException("unsupported_change");

    private static int Int(string value) => int.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^diff --git a/(\S+) b/(\S+)$", RegexOptions.CultureInvariant)]
    private static partial Regex DiffHeader();

    [GeneratedRegex(@"^@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@", RegexOptions.CultureInvariant)]
    private static partial Regex HunkHeader();
}
