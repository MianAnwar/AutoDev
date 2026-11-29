namespace AutoDev.Policy.Paths;

/// <summary>
/// Normalizes repo-relative paths from model tool calls and diffs (spec Sections 5.3 and 9.1). A path that is absolute,
/// escapes the workspace, uses backslashes or control characters, or points into <c>.git</c> is rejected.
/// </summary>
public static class RepoPaths
{
    /// <summary>The normalized path, or null when it is not a safe repo-relative path.</summary>
    public static string? Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 1024) return null;
        if (path.Any(c => char.IsControl(c) || c == '\\')) return null;
        string trimmed = path.Trim();
        if (trimmed.StartsWith('/') || trimmed.StartsWith('~') || (trimmed.Length > 1 && trimmed[1] == ':')) return null;
        var segments = new List<string>();
        foreach (string segment in trimmed.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == ".") continue;
            if (segment == "..") return null;
            segments.Add(segment);
        }
        if (segments.Count == 0) return null;
        if (string.Equals(segments[0], ".git", StringComparison.OrdinalIgnoreCase)) return null;
        return string.Join('/', segments);
    }

    /// <summary>The file name part of a path.</summary>
    public static string FileName(string path) => path[(path.LastIndexOf('/') + 1)..];
}
