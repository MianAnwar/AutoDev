namespace AutoDev.Sandbox.Daemon.Execution;

/// <summary>
/// <c>sandboxd</c>'s re-check of the <c>run_command(argv)</c> grammar (spec Section 5.3; the PEP checks first):
/// <list type="bullet">
/// <item><c>dotnet</c> with <c>build</c>, <c>test</c>, <c>format</c>, <c>restore</c> or <c>list</c> only; no <c>-p:</c> or
/// <c>/p:</c> property containing <c>Exec</c> and no MSBuild response files;</item>
/// <item>read-only <c>git</c> (<c>log</c>, <c>show</c>, <c>diff</c>, <c>status</c>, <c>blame</c>) without <c>-c</c>,
/// <c>--exec-path</c>, <c>--config-env</c> or the options that read or write files outside the repo;</item>
/// <item><c>rg</c> (without preprocessors or decompressors), <c>ls</c>, <c>cat</c>, <c>head</c>, <c>tail</c> and <c>wc</c>.</item>
/// </list>
/// argv[0] must be a bare name; it maps to a configured absolute path, so PATH is never searched. Arguments may not be
/// absolute paths, climb with <c>..</c>, or be shell operators (there is no shell, so these are always mistakes).
/// </summary>
public static class CommandAllowlist
{
    private const int MaxArguments = 64;
    private const int MaxArgumentLength = 4096;

    /// <summary>The allowlisted executables (bare names).</summary>
    public static readonly IReadOnlySet<string> Executables = new HashSet<string>(StringComparer.Ordinal) { "dotnet", "git", "rg", "ls", "cat", "head", "tail", "wc" };

    private static readonly HashSet<string> DotnetSubcommands = ["build", "test", "format", "restore", "list"];
    private static readonly HashSet<string> GitSubcommands = ["log", "show", "diff", "status", "blame"];
    private static readonly HashSet<string> ShellOperators = ["|", "||", "&", "&&", ";", ";;", ">", ">>", "<", "<<", "<<<", "2>", "2>&1", "&>"];

    // git options that run programs, read files outside the repo or write files (spec Section 5.3 plus read/write escapes).
    private static readonly HashSet<string> GitDenied =
        ["-c", "--exec-path", "--config-env", "--git-dir", "--work-tree", "--namespace", "--super-prefix", "--output", "--no-index",
         "--contents", "--ignore-revs-file", "--ext-diff", "--textconv", "--open-files-in-pager"];

    // rg options that run other programs.
    private static readonly HashSet<string> RgDenied = ["--pre", "--pre-glob", "--search-zip", "--hostname-bin"];

    private static readonly string[] PropertyPrefixes = ["-p:", "/p:", "-property:", "/property:", "--property:"];
    private static readonly HashSet<string> PropertySwitches = ["-p", "/p", "-property", "/property", "--property"];

    /// <summary>Returns null when <paramref name="argv"/> is allowed, otherwise the denial reason.</summary>
    public static string? Check(IReadOnlyList<string> argv)
    {
        if (argv.Count == 0) return "argv is empty";
        if (argv.Count > MaxArguments) return "Too many arguments";
        if (argv.Any(a => a.Length > MaxArgumentLength || a.Any(char.IsControl))) return "Arguments may not contain control characters";
        string executable = argv[0];
        if (!Executables.Contains(executable)) return "The executable is not allowlisted";

        foreach (string argument in argv.Skip(1))
        {
            if (ShellOperators.Contains(argument) || argument.Contains('`') || argument.Contains("$(", StringComparison.Ordinal))
                return "Shell operators are not supported (argv only)";
            if (argument.StartsWith('/') && !IsMsBuildSwitch(executable, argument)) return "Absolute paths are not allowed";
            if (argument.StartsWith('~')) return "Home-relative paths are not allowed";
            if (argument.Replace('\\', '/').Split('/', '=', ':', ';', ',').Contains("..")) return "Path traversal is not allowed";
        }

        return executable switch
        {
            "dotnet" => CheckDotnet(argv),
            "git" => argv.Count < 2 || !GitSubcommands.Contains(argv[1]) ? "git allows only log, show, diff, status and blame"
                : argv.Skip(2).Any(a => GitDenied.Contains(OptionName(a))) ? "This git option is not allowed" : null,
            "rg" => argv.Skip(1).Any(a => RgDenied.Contains(OptionName(a)) || IsShortBundleWith(a, 'z')) ? "rg preprocessors and decompressors are not allowed" : null,
            _ => null,
        };
    }

    private static string? CheckDotnet(IReadOnlyList<string> argv)
    {
        if (argv.Count < 2 || !DotnetSubcommands.Contains(argv[1])) return "dotnet allows only build, test, format, restore and list";
        for (int i = 2; i < argv.Count; i++)
        {
            string argument = argv[i];
            if (argument.StartsWith('@')) return "MSBuild response files are not allowed";
            bool isProperty = PropertyPrefixes.Any(p => argument.StartsWith(p, StringComparison.OrdinalIgnoreCase))
                || PropertySwitches.Contains(argv[i - 1].ToLowerInvariant());
            if (isProperty && argument.Contains("exec", StringComparison.OrdinalIgnoreCase)) return "Properties containing Exec are not allowed";
        }
        return null;
    }

    private static string OptionName(string argument)
    {
        int equals = argument.IndexOf('=');
        return equals > 0 ? argument[..equals] : argument;
    }

    private static bool IsShortBundleWith(string argument, char option) =>
        argument.Length > 1 && argument[0] == '-' && argument[1] != '-' && argument.Contains(option);

    // MSBuild accepts /switch:value syntax (for example /p:Configuration=Release); those are switches, not paths.
    private static bool IsMsBuildSwitch(string executable, string argument)
    {
        int colon = argument.IndexOf(':');
        return executable == "dotnet" && colon > 1 && !argument.AsSpan(1, colon - 1).Contains('/');
    }
}
