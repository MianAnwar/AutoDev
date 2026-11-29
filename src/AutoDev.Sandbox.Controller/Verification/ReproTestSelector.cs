using System.Text.RegularExpressions;

namespace AutoDev.Sandbox.Controller.Verification;

/// <summary>
/// The <c>dotnet test --filter</c> for the repro tests of a <c>repro.patch</c> (spec Section 5.3).
/// <list type="bullet">
/// <item><see cref="FilterFor"/>: the test names the Reproducer submitted (<c>submit_repro</c>). They are model-chosen, so
/// each must be a plain fully qualified name whose test method or class the patch adds; otherwise there is no filter.</item>
/// <item><see cref="Filter"/>: derived from the patch when no names were submitted: test classes declared on added lines,
/// else test methods added under <c>[Fact]</c>, <c>[Theory]</c>, <c>[Test]</c> or <c>[TestMethod]</c>.</item>
/// </list>
/// </summary>
public static partial class ReproTestSelector
{
    /// <summary>At most this many filter terms.</summary>
    public const int MaxTerms = 20;

    /// <summary>The filter derived from the patch, or null when it adds no recognizable test.</summary>
    public static string? Filter(string patch)
    {
        (SortedSet<string> classes, SortedSet<string> methods) = AddedTests(patch);
        IEnumerable<string> terms = classes.Count > 0
            ? classes.Select(c => $"FullyQualifiedName~.{c}.")
            : methods.Select(m => $"Name={m}");
        string[] selected = terms.Take(MaxTerms).ToArray();
        return selected.Length == 0 ? null : string.Join('|', selected);
    }

    /// <summary>
    /// The exact-name filter for the submitted <paramref name="testNames"/>, or null when there are none, more than
    /// <see cref="MaxTerms"/>, or any is not a fully qualified name (identifiers joined by <c>.</c> or <c>+</c>, so no
    /// filter operator can appear) whose method or class the patch adds.
    /// </summary>
    public static string? FilterFor(IReadOnlyList<string> testNames, string patch)
    {
        if (testNames.Count is 0 or > MaxTerms || !testNames.All(IsTestName)) return null;
        (SortedSet<string> classes, SortedSet<string> methods) = AddedTests(patch);
        foreach (string name in testNames)
        {
            string[] segments = name.Split('.', '+');
            if (!methods.Contains(segments[^1]) && !classes.Contains(segments[^2])) return null;
        }
        return string.Join('|', testNames.Distinct(StringComparer.Ordinal).Select(n => $"FullyQualifiedName={n}"));
    }

    /// <summary>True for a fully qualified test name: at least a class and a method, at most 512 characters.</summary>
    public static bool IsTestName(string name) => name.Length <= 512 && TestName().IsMatch(name);

    private static (SortedSet<string> Classes, SortedSet<string> Methods) AddedTests(string patch)
    {
        var classes = new SortedSet<string>(StringComparer.Ordinal);
        var methods = new SortedSet<string>(StringComparer.Ordinal);
        bool csharp = false, afterTestAttribute = false, inHunk = false;
        foreach (string raw in patch.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (line.StartsWith("diff --git ", StringComparison.Ordinal) || line.StartsWith("@@", StringComparison.Ordinal))
            {
                inHunk = line.StartsWith("@@", StringComparison.Ordinal);
                continue;
            }
            if (!inHunk && line.StartsWith("+++ ", StringComparison.Ordinal))
            {
                csharp = line.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
                afterTestAttribute = false;
                continue;
            }
            if (!csharp || !line.StartsWith('+')) continue;
            string added = line[1..];
            if (ClassDeclaration().Match(added) is { Success: true } type) classes.Add(type.Groups[1].Value);
            if (TestAttribute().IsMatch(added)) afterTestAttribute = true;
            else if (afterTestAttribute && MethodDeclaration().Match(added) is { Success: true } method)
            {
                methods.Add(method.Groups[1].Value);
                afterTestAttribute = false;
            }
        }
        return (classes, methods);
    }

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*(?:[.+][A-Za-z_][A-Za-z0-9_]*)+\z")]
    private static partial Regex TestName();

    [GeneratedRegex(@"\bclass\s+([A-Za-z_][A-Za-z0-9_]*)")]
    private static partial Regex ClassDeclaration();

    [GeneratedRegex(@"\[\s*(?:Fact|Theory|Test|TestMethod|TestCase)\b")]
    private static partial Regex TestAttribute();

    [GeneratedRegex(@"\b(?:void|Task|ValueTask)\s+([A-Za-z_][A-Za-z0-9_]*)\s*\(")]
    private static partial Regex MethodDeclaration();
}
