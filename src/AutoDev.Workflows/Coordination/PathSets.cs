namespace AutoDev.Workflows.Coordination;

/// <summary>
/// Path-set overlap for repo leases (spec Section 10.2): two sets overlap when any path equals another, or one is a
/// directory glob (<c>dir/**</c>, <c>dir/*</c> or <c>dir/</c>) that contains the other. Pure and ordinal.
/// </summary>
public static class PathSets
{
    /// <summary>True when any path of <paramref name="left"/> overlaps any path of <paramref name="right"/>.</summary>
    public static bool Overlap(IReadOnlyList<string> left, IReadOnlyList<string> right) =>
        left.Any(a => right.Any(b => Overlaps(a, b)));

    /// <summary>True when the two paths can touch the same file.</summary>
    public static bool Overlaps(string a, string b)
    {
        string x = Normalize(a);
        string y = Normalize(b);
        if (x == y) return true;
        return (IsDirectory(a) && y.StartsWith(x + "/", StringComparison.Ordinal))
            || (IsDirectory(b) && x.StartsWith(y + "/", StringComparison.Ordinal))
            || (IsDirectory(a) && IsDirectory(b) && (x.StartsWith(y + "/", StringComparison.Ordinal) || y.StartsWith(x + "/", StringComparison.Ordinal)));
    }

    private static bool IsDirectory(string path) =>
        path.EndsWith("/**", StringComparison.Ordinal) || path.EndsWith("/*", StringComparison.Ordinal) || path.EndsWith('/');

    private static string Normalize(string path)
    {
        string p = path.Replace('\\', '/');
        if (p.StartsWith("./", StringComparison.Ordinal)) p = p[2..];
        if (p.EndsWith("/**", StringComparison.Ordinal)) p = p[..^3];
        else if (p.EndsWith("/*", StringComparison.Ordinal)) p = p[..^2];
        return p.TrimEnd('/');
    }
}
