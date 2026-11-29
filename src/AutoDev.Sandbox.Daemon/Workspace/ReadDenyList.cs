using System.Text.RegularExpressions;

namespace AutoDev.Sandbox.Daemon.Workspace;

/// <summary>
/// The PHI-fixture deny-list bound by the controller (<c>BindRequest.denied_read_globs</c>, from <c>tool-policy.yaml</c>
/// <c>phiFixtureDenyList</c>; spec Sections 5.3 and 9.1, finding HYG-1). Patterns use the policy's glob dialect: <c>**</c>
/// spans segments, <c>*</c> and <c>?</c> stay inside one, a leading <c>/</c> anchors at the root, a pattern without
/// <c>/</c> matches at any depth, and a trailing <c>/</c> means everything inside. Matching ignores case, as the agent-side
/// PEP does. A path is denied when it or a folder above it matches, and a folder is denied when a pattern names everything
/// inside it (<c>dir/**</c> denies <c>dir</c>). Empty means no restriction. Immutable.
/// </summary>
public sealed class ReadDenyList
{
    /// <summary>At most this many patterns per pod.</summary>
    public const int MaxPatterns = 100;

    private const string GitExcludeMagic = ":(top,exclude,glob,icase)";

    private readonly Rule[] _rules;

    private ReadDenyList(IReadOnlyList<string> patterns)
    {
        Patterns = patterns;
        _rules = patterns.Select(Rule.Create).ToArray();
    }

    /// <summary>No deny-list.</summary>
    public static ReadDenyList Empty { get; } = new([]);

    /// <summary>The patterns as the controller sent them.</summary>
    public IReadOnlyList<string> Patterns { get; }

    /// <summary>True when nothing is denied.</summary>
    public bool IsEmpty => _rules.Length == 0;

    /// <summary>
    /// True for 1 to 512 characters naming something below the root, with no <c>..</c> segment, backslash or control
    /// character. A leading <c>/</c> is allowed (it anchors).
    /// </summary>
    public static bool IsValidPattern(string pattern) =>
        pattern.Length is > 0 and <= 512
        && pattern.Trim().Trim('/').Length > 0
        && !pattern.Any(c => c == '\\' || char.IsControl(c))
        && !pattern.Split('/').Select(s => s.Trim()).Contains("..");

    /// <summary>A list with <paramref name="patterns"/> (already validated); an empty sequence gives <see cref="Empty"/>.</summary>
    public static ReadDenyList Create(IEnumerable<string> patterns) => Empty.With(patterns);

    /// <summary>This list plus <paramref name="patterns"/>, so a re-bind can only add patterns.</summary>
    public ReadDenyList With(IEnumerable<string> patterns)
    {
        List<string> all = Patterns.Union(patterns, StringComparer.Ordinal).ToList();
        return all.Count == Patterns.Count ? this : new ReadDenyList(all);
    }

    /// <summary>True when <paramref name="relativePath"/> (workspace-relative, <c>/</c> separators) or a folder above it is denied.</summary>
    public bool Denies(string relativePath)
    {
        if (_rules.Length == 0 || relativePath.Length == 0) return false;
        int end = -1;
        do
        {
            end = relativePath.IndexOf('/', end + 1);
            string prefix = end < 0 ? relativePath : relativePath[..end];
            if (_rules.Any(r => r.Matches(prefix))) return true;
        }
        while (end >= 0);
        return false;
    }

    /// <summary>
    /// git pathspecs that keep every denied path out of <c>git log</c>, <c>show</c> and <c>diff</c> output, anchored at the
    /// root whatever the working directory (<c>:(top,exclude,glob,icase)</c>).
    /// </summary>
    public IEnumerable<string> GitExcludes() => _rules.SelectMany(r => r.GitExcludes);

    /// <summary>rg arguments that keep every denied path out of a search run from the workspace root.</summary>
    public IEnumerable<string> RgExcludes() => _rules.Select(r => "--iglob=!" + r.Effective);

    // Effective: the pattern anchored at the root (an unanchored one gains "**/"). Inside: for "dir/**", the folder itself.
    private sealed record Rule(string Effective, Regex Self, Regex? Inside)
    {
        public static Rule Create(string pattern)
        {
            string body = pattern.Trim();
            bool anchored = body.StartsWith('/') || body.TrimEnd('/').Contains('/');
            body = body.TrimStart('/');
            if (body.EndsWith('/')) body += "**";
            string effective = anchored ? body : "**/" + body;
            Regex? inside = effective.EndsWith("/**", StringComparison.Ordinal) ? GlobMatcher.Compile(effective[..^3], ignoreCase: true) : null;
            return new Rule(effective, GlobMatcher.Compile(effective, ignoreCase: true), inside);
        }

        public bool Matches(string path) => Self.IsMatch(path) || (Inside?.IsMatch(path) ?? false);

        // A folder matched by a pattern without "/**" hides its contents too, as Denies does.
        public IEnumerable<string> GitExcludes => Effective.EndsWith("/**", StringComparison.Ordinal)
            ? [GitExcludeMagic + Effective]
            : [GitExcludeMagic + Effective, GitExcludeMagic + Effective + "/**"];
    }
}
