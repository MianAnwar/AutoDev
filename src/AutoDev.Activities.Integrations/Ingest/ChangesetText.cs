using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AutoDev.Activities.Integrations.Ingest;

/// <summary>
/// What a commit publishes, read from an <c>impl.changeset</c> (<c>git diff</c> output) for outbound DLP (spec Sections 6.4
/// and 9.1, review finding HYG-2): the added lines of each file, which include the whole content of new files. Removed
/// lines and context already live in the repository, so they are not the commit's egress. Hunk line counts tell content
/// from headers, so an added line that starts with <c>++</c> is still content. Any other line outside a hunk that is not a
/// diff header is scanned too, so a malformed changeset fails closed.
/// </summary>
public static partial class ChangesetText
{
    private static readonly string[] Headers =
    [
        "diff --git ", "index ", "--- ", "+++ ", "new file mode ", "deleted file mode ", "old mode ", "new mode ", "similarity index ",
        "dissimilarity index ", "rename from ", "rename to ", "copy from ", "copy to ",
    ];

    /// <summary>The added text of each file in <paramref name="diff"/>, or null when it is not a unified diff.</summary>
    public static IReadOnlyList<string>? AddedPerFile(string diff)
    {
        string[] lines = diff.Split('\n');
        var files = new List<StringBuilder>();
        var outside = new StringBuilder();
        bool isDiff = false;
        int i = 0;
        while (i < lines.Length)
        {
            string line = lines[i];
            Match hunk = HunkHeader().Match(line);
            if (hunk.Success)
            {
                isDiff = true;
                if (files.Count == 0) files.Add(new StringBuilder());
                i = ReadHunk(lines, i + 1, Count(hunk.Groups["old"]), Count(hunk.Groups["new"]), files[^1]);
                continue;
            }
            if (line.StartsWith("diff --git ", StringComparison.Ordinal))
            {
                isDiff = true;
                files.Add(new StringBuilder());
            }
            else if (!string.IsNullOrWhiteSpace(line) && !Headers.Any(h => line.StartsWith(h, StringComparison.Ordinal)))
            {
                outside.Append(line).Append('\n');
            }
            i++;
        }
        if (!isDiff) return null;
        if (outside.Length > 0) files.Add(outside);
        return files.Select(f => f.ToString()).ToList();
    }

    // Reads one hunk body; returns the index of the first line after it.
    private static int ReadHunk(string[] lines, int i, int oldLeft, int newLeft, StringBuilder added)
    {
        while (i < lines.Length && (oldLeft > 0 || newLeft > 0))
        {
            string line = lines[i];
            if (line.StartsWith('\\'))
            {
                i++;   // "\ No newline at end of file"
                continue;
            }
            char op = line.Length == 0 ? ' ' : line[0];
            if (op == '+')
            {
                added.Append(line, 1, line.Length - 1).Append('\n');
                newLeft--;
            }
            else if (op == '-')
            {
                oldLeft--;
            }
            else if (op == ' ')
            {
                oldLeft--;
                newLeft--;
            }
            else
            {
                break;
            }
            i++;
        }
        return i;
    }

    private static int Count(Group group) => group.Success ? int.Parse(group.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture) : 1;

    [GeneratedRegex(@"^@@ -\d+(?:,(?<old>\d+))? \+\d+(?:,(?<new>\d+))? @@", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, 2000)]
    private static partial Regex HunkHeader();
}
