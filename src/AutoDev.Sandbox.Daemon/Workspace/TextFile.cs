using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AutoDev.Sandbox.Daemon.Workspace;

/// <summary>
/// Line handling shared by <c>read_file</c> and the text editor. A line is the text between <c>\n</c> separators with a
/// trailing <c>\r</c> removed; a final newline does not start an extra line. <c>ValidateEvidence</c> in the controller
/// splits lines the same way when it checks quote hashes (spec Section 5.3).
/// </summary>
public static class TextFile
{
    /// <summary>At most 400 lines per windowed read (spec Section 5.3).</summary>
    public const int MaxLinesPerRead = 400;

    /// <summary>Tool output cap: 30,000 characters (spec Section 5.3).</summary>
    public const int MaxOutputChars = 30_000;

    /// <summary>Files larger than this are not read as text.</summary>
    public const int MaxReadBytes = 8 * 1024 * 1024;

    /// <summary>Writes above 256 KB are refused: <c>ValidateChangeset</c> rejects such files anyway (spec Section 5.3).</summary>
    public const int MaxWriteBytes = 256 * 1024;

    /// <summary>Lowercase hex SHA-256.</summary>
    public static string Sha256(ReadOnlySpan<byte> content) => Convert.ToHexStringLower(SHA256.HashData(content));

    /// <summary>True when the first 8,000 bytes contain a NUL (git's binary heuristic).</summary>
    public static bool LooksBinary(ReadOnlySpan<byte> content) => content[..Math.Min(content.Length, 8000)].Contains((byte)0);

    /// <summary>The lines of <paramref name="text"/>.</summary>
    public static string[] Lines(string text)
    {
        if (text.Length == 0) return [];
        string[] lines = text.Split('\n');
        int count = text.EndsWith('\n') ? lines.Length - 1 : lines.Length;
        var result = new string[count];
        for (int i = 0; i < count; i++) result[i] = lines[i].EndsWith('\r') ? lines[i][..^1] : lines[i];
        return result;
    }

    /// <summary>
    /// Clamps a 1-based inclusive window: a missing start is 1, a missing end is start + 399, the window never exceeds
    /// 400 lines or the file. Returns false when the start lies beyond the end of a non-empty file.
    /// </summary>
    public static bool TryWindow(int totalLines, int startLine, int endLine, out int start, out int end)
    {
        start = Math.Max(1, startLine);
        end = endLine <= 0 ? start + MaxLinesPerRead - 1 : endLine;
        end = Math.Min(Math.Min(end, start + MaxLinesPerRead - 1), totalLines);
        if (totalLines == 0) { start = 1; end = 0; return startLine <= 1; }
        return start <= totalLines && end >= start;
    }

    /// <summary>
    /// Joins lines <paramref name="start"/>..<paramref name="end"/> with <c>\n</c>, stopping before the line that would
    /// pass <see cref="MaxOutputChars"/>; returns the last line actually included.
    /// </summary>
    public static string Join(string[] lines, int start, int end, out int lastIncluded, bool numbered = false)
    {
        var builder = new StringBuilder();
        lastIncluded = start - 1;
        for (int line = start; line <= end; line++)
        {
            string text = numbered ? $"{line.ToString(CultureInfo.InvariantCulture),6}\t{lines[line - 1]}" : lines[line - 1];
            int needed = text.Length + (builder.Length > 0 ? 1 : 0);
            if (builder.Length + needed > MaxOutputChars && line > start) break;
            if (builder.Length > 0) builder.Append('\n');
            builder.Append(text.Length > MaxOutputChars ? text[..MaxOutputChars] : text);
            lastIncluded = line;
        }
        return builder.ToString();
    }
}
