namespace AutoDev.Activities.Integrations.WorkContext;

/// <summary>Token-set similarity used to score duplicate candidates retrieved by code (spec Section 2.3 row 8).</summary>
public static class TextSimilarity
{
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "and", "for", "with", "that", "this", "from", "when", "into", "after", "before", "have", "has", "was", "were", "are", "not",
        "but", "they", "their", "there", "which", "while", "will", "would", "should", "could", "does", "doesn", "error", "issue", "bug",
    };

    /// <summary>Lowercase words of 3 or more letters or digits, without stop words or masked tokens.</summary>
    public static IReadOnlySet<string> Tokens(string text) =>
        new string(text.Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length >= 3 && !StopWords.Contains(w))
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>Jaccard similarity of the token sets, 0 to 1.</summary>
    public static double Jaccard(string a, string b)
    {
        IReadOnlySet<string> x = Tokens(a), y = Tokens(b);
        if (x.Count == 0 || y.Count == 0) return 0;
        int shared = x.Count(y.Contains);
        return (double)shared / (x.Count + y.Count - shared);
    }

    /// <summary>Up to <paramref name="max"/> search terms, longest first.</summary>
    public static string SearchTerms(string text, int max = 6) =>
        string.Join(' ', Tokens(text).Where(t => t.Length >= 4 && !t.All(char.IsDigit)).OrderByDescending(t => t.Length).ThenBy(t => t, StringComparer.Ordinal).Take(max));
}
