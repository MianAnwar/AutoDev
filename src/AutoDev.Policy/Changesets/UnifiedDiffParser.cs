using System.Text;
using System.Text.RegularExpressions;

namespace AutoDev.Policy.Changesets;

/// <summary>
/// Parses the <c>impl.changeset</c> body, which <c>sandboxd</c> produces with
/// <c>git diff --no-ext-diff --no-textconv --binary</c> (spec Section 5.3). The parser is strict: a header it does not
/// understand fails the parse, so <c>ValidateChangeset</c> rejects what it cannot read instead of skipping it.
/// </summary>
public static partial class UnifiedDiffParser
{
    /// <summary>Parses <paramref name="diff"/>; throws <see cref="FormatException"/> on malformed input.</summary>
    public static ParsedDiff Parse(string diff)
    {
        var files = new List<DiffFile>();
        DiffFile? current = null;
        int oldLine = 0, newLine = 0, oldRemaining = 0, newRemaining = 0;
        bool inBinaryPatch = false;

        foreach (string raw in diff.Split('\n'))
        {
            string line = raw.EndsWith('\r') ? raw[..^1] : raw;
            if (line.StartsWith("diff --git ", StringComparison.Ordinal))
            {
                if (oldRemaining > 0 || newRemaining > 0) throw new FormatException("Truncated hunk");
                current = new DiffFile { Path = ParseGitHeaderPath(line) };
                files.Add(current);
                inBinaryPatch = false;
                continue;
            }
            if (current is null)
            {
                if (line.Length == 0) continue;
                throw new FormatException("Diff content before the first file header");
            }
            if (inBinaryPatch) continue;

            if (oldRemaining > 0 || newRemaining > 0)
            {
                if (line.StartsWith('+')) { current.Added.Add(new DiffLine(newLine++, line[1..])); newRemaining--; }
                else if (line.StartsWith('-')) { current.Removed.Add(new DiffLine(oldLine++, line[1..])); oldRemaining--; }
                else if (line.StartsWith(' ') || line.Length == 0) { oldLine++; newLine++; oldRemaining--; newRemaining--; }
                else if (!line.StartsWith('\\')) throw new FormatException("Unexpected line inside a hunk");
                continue;
            }
            if (line.StartsWith("\\", StringComparison.Ordinal)) continue;
            if (line.StartsWith("@@", StringComparison.Ordinal))
            {
                Match hunk = HunkHeader().Match(line);
                if (!hunk.Success) throw new FormatException("Malformed hunk header");
                oldLine = Number(hunk.Groups[1].Value);
                oldRemaining = hunk.Groups[2].Success ? Number(hunk.Groups[2].Value) : 1;
                newLine = Number(hunk.Groups[3].Value);
                newRemaining = hunk.Groups[4].Success ? Number(hunk.Groups[4].Value) : 1;
                continue;
            }

            if (line.StartsWith("old mode ", StringComparison.Ordinal)) current.OldMode = line[9..].Trim();
            else if (line.StartsWith("new mode ", StringComparison.Ordinal)) current.NewMode = line[9..].Trim();
            else if (line.StartsWith("new file mode ", StringComparison.Ordinal)) { current.Kind = DiffFileKind.Added; current.NewMode = line[14..].Trim(); }
            else if (line.StartsWith("deleted file mode ", StringComparison.Ordinal)) { current.Kind = DiffFileKind.Deleted; current.OldMode = line[18..].Trim(); }
            else if (line.StartsWith("rename from ", StringComparison.Ordinal)) { current.Kind = DiffFileKind.Renamed; current.OldPath = Unquote(line[12..]); }
            else if (line.StartsWith("rename to ", StringComparison.Ordinal)) current.Kind = DiffFileKind.Renamed;
            else if (line.StartsWith("copy from ", StringComparison.Ordinal) || line.StartsWith("copy to ", StringComparison.Ordinal)) current.Kind = DiffFileKind.Added;
            else if (line.StartsWith("similarity index ", StringComparison.Ordinal) || line.StartsWith("dissimilarity index ", StringComparison.Ordinal)) { }
            else if (line.StartsWith("index ", StringComparison.Ordinal))
            {
                string[] parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 3) { current.OldMode ??= parts[2]; current.NewMode ??= parts[2]; }
            }
            else if (line.StartsWith("--- ", StringComparison.Ordinal) || line.StartsWith("+++ ", StringComparison.Ordinal)) { }
            else if (line.StartsWith("Binary files ", StringComparison.Ordinal)) current.Binary = true;
            else if (line == "GIT binary patch") { current.Binary = true; inBinaryPatch = true; }
            else if (line.Length == 0) { }
            else throw new FormatException("Unrecognized diff header line");
        }
        if (oldRemaining > 0 || newRemaining > 0) throw new FormatException("Truncated hunk");
        return new ParsedDiff(files);
    }

    private static int Number(string digits) => int.Parse(digits, System.Globalization.CultureInfo.InvariantCulture);

    private static string ParseGitHeaderPath(string line)
    {
        // diff --git a/<old> b/<new>; quoted when the path has special characters.
        string rest = line[11..];
        if (rest.StartsWith('"'))
        {
            int close = ClosingQuote(rest, 0);
            string afterOld = rest[(close + 1)..].TrimStart();
            return StripPrefix(Unquote(afterOld), "b/");
        }
        int split = rest.IndexOf(" b/", StringComparison.Ordinal);
        if (split < 0) throw new FormatException("Malformed diff --git header");
        string newPart = rest[(split + 1)..];
        return StripPrefix(Unquote(newPart), "b/");
    }

    private static string StripPrefix(string path, string prefix) =>
        path.StartsWith(prefix, StringComparison.Ordinal) ? path[prefix.Length..] : throw new FormatException("Unexpected diff path prefix");

    private static int ClosingQuote(string text, int open)
    {
        for (int i = open + 1; i < text.Length; i++)
        {
            if (text[i] == '\\') { i++; continue; }
            if (text[i] == '"') return i;
        }
        throw new FormatException("Unterminated quoted path");
    }

    /// <summary>Removes Git's C-style quoting from a path.</summary>
    internal static string Unquote(string value)
    {
        string text = value.Trim();
        if (!text.StartsWith('"')) return text;
        int close = ClosingQuote(text, 0);
        var bytes = new List<byte>();
        for (int i = 1; i < close; i++)
        {
            char c = text[i];
            if (c != '\\') { bytes.AddRange(Encoding.UTF8.GetBytes(c.ToString())); continue; }
            char next = text[++i];
            switch (next)
            {
                case 'n': bytes.Add((byte)'\n'); break;
                case 't': bytes.Add((byte)'\t'); break;
                case '"': bytes.Add((byte)'"'); break;
                case '\\': bytes.Add((byte)'\\'); break;
                case >= '0' and <= '7':
                    bytes.Add(Convert.ToByte(text.Substring(i, 3), 8));
                    i += 2;
                    break;
                default: throw new FormatException("Unknown escape in quoted path");
            }
        }
        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    [GeneratedRegex(@"^@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex HunkHeader();
}
