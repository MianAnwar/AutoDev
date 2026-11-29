using System.Text.Json;

namespace AutoDev.Sandbox.Controller.Verification;

/// <summary>An <c>expectedTestChanges[]</c> entry of the approved option (spec Section 6.1).</summary>
public sealed record ExpectedTestChange(string Test, string OldExpected, string NewExpected);

/// <summary>A modified pre-existing assertion (<c>assertion_changed</c>) and whether the approved option lists it.</summary>
public sealed record AssertionChange(string Path, string Removed, string? Added, bool Listed);

/// <summary>
/// Finds modified pre-existing assertions in <c>impl.changeset</c> for <c>verify.report.changedExistingAssertions</c>
/// (spec Sections 5.3 and 6.1): removed assertion lines in test files that existed at the base, paired in order with the
/// added assertion lines of the same hunk. Each must match an <c>expectedTestChanges[]</c> entry (old expected value on
/// the removed line, new expected value on the added one); an unmatched one is a ScopeViolation for the workflow.
/// </summary>
public static class AssertionChangeAnalyzer
{
    private static readonly string[] AssertionMarkers = ["Assert.", ".Should", "Expect("];

    /// <summary>The <c>expectedTestChanges[]</c> of the approved option JSON, or none.</summary>
    public static IReadOnlyList<ExpectedTestChange> ParseExpected(byte[]? approvedOption)
    {
        if (approvedOption is null) return [];
        using JsonDocument document = JsonDocument.Parse(approvedOption, new JsonDocumentOptions { MaxDepth = 32 });
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("expectedTestChanges", out JsonElement changes)
            || changes.ValueKind != JsonValueKind.Array) return [];
        return changes.EnumerateArray()
            .Where(c => c.ValueKind == JsonValueKind.Object)
            .Select(c => new ExpectedTestChange(Text(c, "test"), Text(c, "oldExpected"), Text(c, "newExpected")))
            .ToList();
    }

    /// <summary>Every modified pre-existing assertion in <paramref name="diff"/>.</summary>
    public static IReadOnlyList<AssertionChange> Analyze(string diff, IReadOnlyList<ExpectedTestChange> expected)
    {
        var changes = new List<AssertionChange>();
        string? path = null;
        bool preExistingTest = false, inHunk = false;
        var removed = new List<string>();
        var added = new List<string>();
        foreach (string raw in diff.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (line.StartsWith("diff --git ", StringComparison.Ordinal) || line.StartsWith("@@", StringComparison.Ordinal))
            {
                Flush();
                inHunk = line.StartsWith("@@", StringComparison.Ordinal);
                if (!inHunk) { path = null; preExistingTest = false; }
                continue;
            }
            if (!inHunk && line.StartsWith("--- ", StringComparison.Ordinal)) { preExistingTest = line != "--- /dev/null"; continue; }
            if (!inHunk && line.StartsWith("+++ ", StringComparison.Ordinal))
            {
                path = line.StartsWith("+++ b/", StringComparison.Ordinal) ? line[6..] : null;
                preExistingTest &= path is not null && IsTestFile(path);
                continue;
            }
            if (!preExistingTest) continue;
            if (line.StartsWith('-') && IsAssertion(line)) removed.Add(line[1..].Trim());
            else if (line.StartsWith('+') && IsAssertion(line)) added.Add(line[1..].Trim());
        }
        Flush();
        return changes;

        void Flush()
        {
            for (int i = 0; i < removed.Count; i++)
            {
                string? replacement = i < added.Count ? added[i] : null;
                bool listed = expected.Any(e => e.OldExpected.Length > 0 && removed[i].Contains(e.OldExpected, StringComparison.Ordinal)
                    && (replacement?.Contains(e.NewExpected, StringComparison.Ordinal) ?? e.NewExpected.Length == 0));
                changes.Add(new AssertionChange(path ?? "", Cap(removed[i]), replacement is null ? null : Cap(replacement), listed));
            }
            removed.Clear();
            added.Clear();
        }
    }

    private static bool IsAssertion(string line) => AssertionMarkers.Any(m => line.Contains(m, StringComparison.Ordinal));

    private static bool IsTestFile(string path)
    {
        string[] segments = path.Split('/');
        return segments[..^1].Any(s => s.Equals("test", StringComparison.OrdinalIgnoreCase) || s.Equals("tests", StringComparison.OrdinalIgnoreCase) || s.EndsWith(".Tests", StringComparison.OrdinalIgnoreCase))
            || segments[^1].EndsWith("Tests.cs", StringComparison.Ordinal) || segments[^1].EndsWith("Test.cs", StringComparison.Ordinal);
    }

    private static string Cap(string line) => line.Length > 300 ? line[..300] : line;

    private static string Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
}
