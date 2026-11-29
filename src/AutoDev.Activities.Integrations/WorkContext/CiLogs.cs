using System.Text.RegularExpressions;

namespace AutoDev.Activities.Integrations.WorkContext;

/// <summary>
/// Parsing of GitHub Actions job logs for <c>ci.summary</c> (spec Section 2.3 row 30). Logs are untrusted: only test names
/// that look like identifiers are kept as values, and the excerpt is the log's tail, which the caller redacts and fences.
/// </summary>
public static partial class CiLogs
{
    /// <summary>Only the last part of a log is read (failures and the test summary are at the end).</summary>
    public const int MaxLogChars = 1_000_000;

    /// <summary>At most this many failed test names per job.</summary>
    public const int MaxTests = 50;

    /// <summary>The excerpt: the last lines of the log, capped in lines and characters before redaction.</summary>
    public const int ExcerptLines = 40, ExcerptChars = 4_000;

    /// <summary>The failed test names, in first-seen order: dotnet test, Microsoft.Testing.Platform and pytest formats.</summary>
    public static IReadOnlyList<string> FailedTests(string log)
    {
        var names = new List<string>();
        foreach (string line in Lines(log))
        {
            Match match = FailedTest().Match(line);
            if (!match.Success) continue;
            string name = match.Groups["name"].Value;
            if (TestName().IsMatch(name) && !names.Contains(name, StringComparer.Ordinal)) names.Add(name);
            if (names.Count == MaxTests) break;
        }
        return names;
    }

    /// <summary>The last non-empty lines of the log without GitHub's timestamp prefix, capped.</summary>
    public static string Excerpt(string log)
    {
        string text = string.Join('\n', Lines(log).Where(l => l.Trim().Length > 0).TakeLast(ExcerptLines));
        return text.Length <= ExcerptChars ? text : text[^ExcerptChars..];
    }

    private static IEnumerable<string> Lines(string log) =>
        (log.Length <= MaxLogChars ? log : log[^MaxLogChars..]).Split('\n').Select(l => Timestamp().Replace(l.TrimEnd('\r'), ""));

    // "  Failed Ns.Class.Method [12 ms]" (dotnet test), "failed Ns.Class.Method (12ms)" (MTP), "FAILED tests/x.py::test_y" (pytest).
    [GeneratedRegex(@"^\s*(?:Failed|failed)\s+(?<name>\S+)\s+[\[(]|^FAILED\s+(?<name>\S+::\S+)", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex FailedTest();

    [GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9_.:/<>,`+\[\]-]{0,299}$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex TestName();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?Z\s?", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Timestamp();
}
