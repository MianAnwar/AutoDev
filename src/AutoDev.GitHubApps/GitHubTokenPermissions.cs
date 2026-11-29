namespace AutoDev.GitHubApps;

/// <summary>
/// The permissions an installation token is narrowed to (spec Section 8.6: tokens are narrowed by repository and
/// permissions; Section 3.1: <c>repo-fetcher</c> clones with a <c>contents: read</c> token). GitHub refuses a request for a
/// permission the App does not hold, so narrowing never widens a token. Only <c>read</c> and <c>write</c> are accepted:
/// AutoDev never asks for <c>admin</c>.
/// </summary>
public sealed class GitHubTokenPermissions
{
    private GitHubTokenPermissions(SortedDictionary<string, string> grants)
    {
        Grants = grants;
        Key = string.Join(',', grants.Select(g => $"{g.Key}:{g.Value}"));
    }

    /// <summary>No narrowing: the token carries every permission the installation grants the App.</summary>
    public static GitHubTokenPermissions Installation { get; } = new(new SortedDictionary<string, string>(StringComparer.Ordinal));

    /// <summary><c>contents: read</c> only, for clones in <c>repo-fetcher</c> (spec Sections 3.1 and 8.6).</summary>
    public static GitHubTokenPermissions ContentsRead { get; } = Of(("contents", "read"));

    /// <summary>The requested permissions by GitHub name (for example <c>contents</c>, <c>pull_requests</c>), ordered by name.</summary>
    public IReadOnlyDictionary<string, string> Grants { get; }

    /// <summary>True when the token is narrowed below the installation's grant.</summary>
    public bool IsNarrowed => Grants.Count > 0;

    /// <summary>A canonical form, for cache keys.</summary>
    internal string Key { get; }

    /// <summary>A permission set of <paramref name="grants"/>, each a GitHub permission name and <c>read</c> or <c>write</c>.</summary>
    public static GitHubTokenPermissions Of(params ReadOnlySpan<(string Permission, string Access)> grants)
    {
        var map = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach ((string permission, string access) in grants)
        {
            if (permission.Length == 0 || !permission.All(c => c is (>= 'a' and <= 'z') or '_'))
                throw new ArgumentException($"Invalid GitHub permission name '{permission}'", nameof(grants));
            if (access is not ("read" or "write")) throw new ArgumentException($"Unsupported access '{access}' for {permission}", nameof(grants));
            if (!map.TryAdd(permission, access)) throw new ArgumentException($"Permission {permission} is listed twice", nameof(grants));
        }
        return new GitHubTokenPermissions(map);
    }
}
