using AutoDev.Policy.Evaluation;
using AutoDev.Policy.Paths;

namespace AutoDev.Agents.Pep;

/// <summary>
/// The <c>run_command</c> argv grammar (spec Sections 5.3 and 5.6): no shell; <c>dotnet</c> with build, test, format,
/// restore or list only, no property containing <c>Exec</c>; read-only <c>git</c> (log, show, diff, status, blame)
/// without <c>-c</c>, <c>--exec-path</c>, <c>--config-env</c>, external diff drivers, output files or
/// <c>--follow</c>; <c>rg</c> without preprocessors, decompressors or symlink following; <c>ls</c>, <c>cat</c>,
/// <c>head</c>, <c>tail</c>, <c>wc</c> on repo-relative paths.
/// <para>
/// The PHI-fixture deny-list (spec Section 9.1, finding HYG-1) applies to every path an argument can name: a bare
/// argument, an option's value, and the path part of git <c>&lt;rev&gt;:&lt;path&gt;</c>, <c>:&lt;stage&gt;:&lt;path&gt;</c>,
/// <c>-L&lt;range&gt;:&lt;path&gt;</c> and <c>:(magic)&lt;path&gt;</c> arguments. A directory, range or glob can still reach
/// fixtures, so the allowed argv carries the deny-list: <c>rg</c> gets <c>--iglob=!&lt;glob&gt;</c> before any
/// <c>--</c> (case-insensitive globs are applied after the model's globs, and the last match wins), and git log, show
/// and diff get <c>:(exclude,glob,icase)&lt;glob&gt;</c> pathspecs. <c>sandboxd</c> re-checks the executables and
/// enforces the deny-list again on resolved real paths.
/// </para>
/// </summary>
public static class ArgvGrammar
{
    private static readonly string[] ShellMetacharacters = [";", "|", "&", ">", "<", "`", "$(", "\n", "\r"];
    private static readonly HashSet<string> DotnetVerbs = new(StringComparer.Ordinal) { "build", "test", "format", "restore", "list" };
    private static readonly HashSet<string> GitVerbs = new(StringComparer.Ordinal) { "log", "show", "diff", "status", "blame" };
    // The git verbs whose output can carry file content; the deny-list is appended to them as exclude pathspecs.
    private static readonly HashSet<string> GitContentVerbs = new(StringComparer.Ordinal) { "log", "show", "diff" };
    private static readonly HashSet<string> FileTools = new(StringComparer.Ordinal) { "ls", "cat", "head", "tail", "wc" };
    private static readonly string[] GitDeniedPrefixes =
        ["--exec-path", "--config-env", "--output", "--git-dir", "--work-tree", "--no-index", "--contents", "--ignore-revs-file"];
    // rg short options that take a value: the rest of the cluster, or the next argument, is that value.
    private const string RgValueFlags = "ABCEMTdefgjmrt";

    private static PepDecision PhiDenied => PepDecision.Deny(DenyReasons.ProtectedPath, "PHI fixtures cannot be read");

    /// <summary>Allow (possibly with the argv to execute in place of the model's), or the deny decision for <paramref name="argv"/>.</summary>
    public static PepDecision Check(IReadOnlyList<string> argv, PathPolicy paths)
    {
        if (argv.Count == 0) return Deny("argv is empty");
        if (argv.Any(a => ShellMetacharacters.Any(m => a.Contains(m, StringComparison.Ordinal))))
            return Deny("shell operators are not allowed; pass one command as argv");
        string tool = argv[0];
        return tool switch
        {
            "dotnet" => CheckDotnet(argv),
            "git" => CheckGit(argv, paths),
            "rg" => CheckRg(argv, paths),
            _ when FileTools.Contains(tool) => CheckFileTool(argv, paths),
            _ => Deny($"{tool} is not an allowlisted executable"),
        };
    }

    /// <summary>
    /// The deny decision for one git revision or path argument that names a PHI fixture, an absolute path or a path
    /// outside the workspace (for example <c>HEAD:tests/fixtures/phi/a.json</c>), or null.
    /// </summary>
    public static PepDecision? CheckGitArgument(string arg, PathPolicy paths)
    {
        if (!arg.StartsWith('-'))
        {
            if (arg.StartsWith('/')) return Deny("paths must be repo-relative");
            if (CheckPath(arg, paths, strict: true) is { } bare) return bare;
        }
        else if (OptionValue(arg) is { } value && CheckPath(value, paths, strict: false) is { } option)
        {
            return option;
        }
        for (int i = arg.IndexOf(':'); i >= 0; i = arg.IndexOf(':', i + 1))
            if (CheckPath(StripPathspecMagic(arg[(i + 1)..]), paths, strict: true) is { } revisionPath) return revisionPath;
        return null;
    }

    private static PepDecision CheckDotnet(IReadOnlyList<string> argv)
    {
        if (argv.Count < 2 || !DotnetVerbs.Contains(argv[1])) return Deny("dotnet allows build, test, format, restore and list only");
        foreach (string arg in argv.Skip(2))
        {
            string lower = arg.ToLowerInvariant();
            bool property = lower.StartsWith("-p:", StringComparison.Ordinal) || lower.StartsWith("/p:", StringComparison.Ordinal) ||
                            lower.StartsWith("--property:", StringComparison.Ordinal) || lower.StartsWith("-property:", StringComparison.Ordinal);
            if (property && lower.Contains("exec", StringComparison.Ordinal)) return Deny("MSBuild properties containing Exec are denied");
            if (lower is "msbuild" or "run" or "exec" or "tool") return Deny($"dotnet {arg} is denied");
            if (lower.StartsWith("-bl", StringComparison.Ordinal) || lower.StartsWith("/bl", StringComparison.Ordinal) || lower.StartsWith("--logger", StringComparison.Ordinal) || lower.StartsWith("-logger", StringComparison.Ordinal))
                return Deny("custom loggers are denied");
            if (argv[1] == "restore" && (lower is "-s" or "--source" || lower.StartsWith("--source", StringComparison.Ordinal) || lower.StartsWith("-s:", StringComparison.Ordinal)))
                return PepDecision.Deny(DenyReasons.EgressDenied, "restore uses the NuGet mirror only; package sources cannot be changed");
        }
        return PepDecision.Allow;
    }

    private static PepDecision CheckGit(IReadOnlyList<string> argv, PathPolicy paths)
    {
        if (argv.Count < 2 || !GitVerbs.Contains(argv[1])) return Deny("git allows log, show, diff, status and blame only, as the first argument");
        foreach (string arg in argv.Skip(2))
        {
            if (arg is "-c" or "-C" or "--ext-diff" or "--textconv" || GitDeniedPrefixes.Any(p => arg.StartsWith(p, StringComparison.Ordinal)))
                return Deny($"git option {arg} is denied");
            // --follow takes exactly one pathspec, so the PHI-fixture exclusions could not be appended.
            if (arg == "--follow") return Deny("git --follow is denied; use git_log for the history of one file");
            if (CheckGitArgument(arg, paths) is { } denied) return denied;
        }
        if (!GitContentVerbs.Contains(argv[1])) return PepDecision.Allow;
        // Without "--", git still reads ":(...)" arguments as pathspecs, so appending works with or without one.
        return PepDecision.AllowArgv([.. argv, .. paths.PhiFixtureGlobs.Select(GitExcludePathspec)]);
    }

    private static PepDecision CheckRg(IReadOnlyList<string> argv, PathPolicy paths)
    {
        bool positional = false;
        foreach (string arg in argv.Skip(1))
        {
            if (!positional && arg == "--")
            {
                positional = true;
                continue;
            }
            if (!positional && arg.StartsWith("--", StringComparison.Ordinal))
            {
                string name = arg.Split('=', 2)[0];
                if (name.StartsWith("--pre", StringComparison.Ordinal) || name is "--search-zip" or "--hostname-bin") return Deny("rg preprocessors are denied");
                if (name is "--follow") return Deny("rg --follow is denied: symlinks could lead to PHI fixtures");
                if (OptionValue(arg) is { } value && CheckPath(value, paths, strict: false) is { } option) return option;
                continue;
            }
            if (!positional && arg.Length > 1 && arg[0] == '-')
            {
                if (RgShortOptions(arg, out string? attached) is { } flag) return flag;
                if (attached is not null && CheckPath(attached, paths, strict: false) is { } option) return option;
                continue;
            }
            if (BarePath(arg, paths) is { } bare) return bare;
        }
        var hardened = argv.ToList();
        int dashDash = hardened.IndexOf("--", 1);
        hardened.InsertRange(dashDash < 0 ? hardened.Count : dashDash, paths.PhiFixtureGlobs.Select(g => "--iglob=!" + g));
        return PepDecision.AllowArgv(hardened);
    }

    // A short-option cluster such as -inL or -ftests/x: denies symlink following and decompression, and returns a
    // value attached to an option that takes one.
    private static PepDecision? RgShortOptions(string arg, out string? attached)
    {
        attached = null;
        for (int i = 1; i < arg.Length; i++)
        {
            char flag = arg[i];
            if (flag == 'L') return Deny("rg -L is denied: symlinks could lead to PHI fixtures");
            if (flag == 'z') return Deny("rg preprocessors are denied");
            if (RgValueFlags.Contains(flag))
            {
                attached = i + 1 < arg.Length ? arg[(i + 1)..] : null;
                return null;
            }
        }
        return null;
    }

    private static PepDecision CheckFileTool(IReadOnlyList<string> argv, PathPolicy paths)
    {
        bool positional = false;
        foreach (string arg in argv.Skip(1))
        {
            if (!positional && arg == "--")
            {
                positional = true;
                continue;
            }
            if (!positional && arg.Length > 1 && arg[0] == '-')
            {
                if (OptionValue(arg) is { } value && CheckPath(value, paths, strict: false) is { } option) return option;
                continue;
            }
            if (BarePath(arg, paths) is { } bare) return bare;
        }
        return PepDecision.Allow;
    }

    private static PepDecision? BarePath(string arg, PathPolicy paths)
    {
        if (arg.StartsWith('/') || arg.Contains("..", StringComparison.Ordinal)) return Deny("paths must be repo-relative");
        return RepoPaths.Normalize(arg) is { } path && paths.IsPhiFixtureOrDirectory(path) ? PhiDenied : null;
    }

    // A value carried inside an option argument: --name=value, or -Xvalue for a short option.
    private static string? OptionValue(string arg)
    {
        if (arg.StartsWith("--", StringComparison.Ordinal)) return arg.IndexOf('=') is var eq and > 0 ? arg[(eq + 1)..] : null;
        return arg.Length > 2 ? arg[2..] : null;
    }

    // A strict candidate must stay inside the workspace; a loose one (an option value that may not be a path at all)
    // is checked against the deny-list only.
    private static PepDecision? CheckPath(string candidate, PathPolicy paths, bool strict)
    {
        string? path = Lexical(candidate);
        if (path is null) return strict ? Deny("paths must be repo-relative") : null;
        return path.Length > 0 && paths.IsPhiFixtureOrDirectory(path) ? PhiDenied : null;
    }

    // Resolves "." and ".." segments; null when the path climbs out of the workspace.
    private static string? Lexical(string candidate)
    {
        var segments = new List<string>();
        foreach (string segment in candidate.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == ".") continue;
            if (segment == "..")
            {
                if (segments.Count == 0) return null;
                segments.RemoveAt(segments.Count - 1);
                continue;
            }
            segments.Add(segment);
        }
        return string.Join('/', segments);
    }

    // ":(icase,top)path", ":!path", ":^path" and ":/path" name the path after the magic.
    private static string StripPathspecMagic(string candidate)
    {
        if (candidate.StartsWith('(') && candidate.IndexOf(')') is var close and > 0) candidate = candidate[(close + 1)..];
        return candidate.TrimStart('/', '!', '^');
    }

    // A policy glob (gitignore style: no slash matches at any depth, a leading slash anchors) as a git glob pathspec,
    // where a pattern is always matched from the repo root.
    private static string GitExcludePathspec(string glob)
    {
        string body = glob.Trim();
        bool anchored = body.StartsWith('/') || body.TrimEnd('/').Contains('/');
        body = body.TrimStart('/');
        if (body.EndsWith('/')) body += "**";
        return ":(exclude,glob,icase)" + (anchored || body.StartsWith("**/", StringComparison.Ordinal) ? body : "**/" + body);
    }

    private static PepDecision Deny(string guidance) => PepDecision.Deny(DenyReasons.NotAllowlisted, guidance);
}
