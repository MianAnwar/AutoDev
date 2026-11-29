using System.Text.RegularExpressions;

namespace AutoDev.Policy.Changesets;

/// <summary>
/// Detects test weakening from removed and added lines (spec Sections 5.3 and 9.1, PEP rule <c>no-test-weakening</c>):
/// fewer test attributes, new skip markers, fewer assertions, or changed assertion text. The PEP runs it on each
/// edit; <c>ValidateChangeset</c> runs it on the exact diff. It is deliberately conservative and language-light
/// (xUnit, NUnit, MSTest and FluentAssertions idioms).
/// </summary>
public static partial class TestWeakeningDetector
{
    /// <summary>Compares the removed and added lines of one file.</summary>
    public static TestChangeAnalysis Analyze(IReadOnlyList<string> removed, IReadOnlyList<string> added)
    {
        int testsRemoved = Math.Max(0, Count(removed, TestAttribute()) - Count(added, TestAttribute()));
        int skipsAdded = Math.Max(0, Count(added, SkipMarker()) - Count(removed, SkipMarker()));
        var removedAsserts = removed.Where(l => Assertion().IsMatch(l)).Select(Normalize).ToList();
        var addedAsserts = added.Where(l => Assertion().IsMatch(l)).Select(Normalize).ToList();
        int assertionsRemoved = Math.Max(0, removedAsserts.Count - addedAsserts.Count);
        int unchanged = removedAsserts.Count(r => addedAsserts.Contains(r));
        int modified = Math.Max(0, Math.Min(removedAsserts.Count, addedAsserts.Count) - unchanged);
        return new TestChangeAnalysis(testsRemoved, skipsAdded, assertionsRemoved, modified);
    }

    /// <summary>Analyzes a whole-file replacement (old content against new content).</summary>
    public static TestChangeAnalysis AnalyzeReplacement(string? oldContent, string newContent) =>
        Analyze(SplitLines(oldContent ?? ""), SplitLines(newContent));

    /// <summary>True when the text declares a test.</summary>
    public static bool DeclaresTests(string text) => TestAttribute().IsMatch(text);

    private static string[] SplitLines(string text) => text.Split('\n');

    private static int Count(IEnumerable<string> lines, Regex pattern) => lines.Sum(l => pattern.Count(l));

    private static string Normalize(string line) => WhiteSpace().Replace(line, "");

    [GeneratedRegex(@"\[\s*(?:Fact|Theory|Test|TestMethod|DataTestMethod|TestCase|TestCaseSource)\b", RegexOptions.CultureInvariant, 250)]
    private static partial Regex TestAttribute();

    [GeneratedRegex(@"\bSkip\s*=|\[\s*Ignore\b|\[\s*Explicit\b|\bAssert\.Skip\w*\(|\bSkip\.(?:If|Unless)\(|\bAssert\.Inconclusive\(|#if\s+false", RegexOptions.CultureInvariant, 250)]
    private static partial Regex SkipMarker();

    [GeneratedRegex(@"\bAssert\.\w+\s*\(|\.Should\(\)|\bVerify\s*\(|\bCollectionAssert\.\w+\s*\(|\bStringAssert\.\w+\s*\(", RegexOptions.CultureInvariant, 250)]
    private static partial Regex Assertion();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant, 250)]
    private static partial Regex WhiteSpace();
}
