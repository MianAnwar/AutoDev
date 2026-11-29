namespace AutoDev.Agents.Pep;

/// <summary>The lines an edit removes and adds (a multiset difference of old and new text).</summary>
public static class LineDelta
{
    /// <summary>Removed and added lines between <paramref name="before"/> and <paramref name="after"/>.</summary>
    public static (IReadOnlyList<string> Removed, IReadOnlyList<string> Added) Between(string before, string after)
    {
        var remaining = after.Split('\n').GroupBy(l => l, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var removed = new List<string>();
        foreach (string line in before.Split('\n'))
        {
            if (remaining.TryGetValue(line, out int count) && count > 0) remaining[line] = count - 1;
            else removed.Add(line);
        }
        var added = remaining.SelectMany(r => Enumerable.Repeat(r.Key, r.Value)).ToList();
        // Keep the added lines in their order of appearance.
        var ordered = after.Split('\n').Where(l => added.Remove(l)).ToList();
        return (removed.Where(l => l.Trim().Length > 0).ToList(), ordered.Where(l => l.Trim().Length > 0).ToList());
    }
}
