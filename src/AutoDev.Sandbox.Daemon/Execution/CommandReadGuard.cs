using AutoDev.Sandbox.Daemon.Workspace;

namespace AutoDev.Sandbox.Daemon.Execution;

/// <summary>
/// Applies the PHI-fixture deny-list to <c>run_command(argv)</c> after <see cref="CommandAllowlist"/> (spec Sections 5.3
/// and 9.1; finding HYG-1). Every argument of the file readers (<c>git</c>, <c>rg</c>, <c>ls</c>, <c>cat</c>, <c>head</c>,
/// <c>tail</c>, <c>wc</c>) is judged as a path: the argument itself, an option value (<c>--opt=value</c>, <c>-xvalue</c>)
/// and, for git, every part after a <c>:</c> (<c>&lt;rev&gt;:&lt;path&gt;</c>, <c>-L&lt;range&gt;:&lt;file&gt;</c>), from
/// the root and from the working directory, by name and by real path. Whole-tree readers cannot show what nobody named:
/// <c>git log</c>, <c>show</c> and <c>diff</c> get root-anchored exclude pathspecs, and <c>rg</c> gets <c>--iglob=!</c>
/// excludes and may not follow symlinks. <c>dotnet</c> reads no file for the caller and is left alone. A false positive
/// (a search pattern that spells a denied path) is refused with the same guidance.
/// </summary>
public static class CommandReadGuard
{
    private const string ArgumentMessage =
        "An argument names a path on the PHI-fixture deny-list: PHI fixtures cannot be read (spec Section 5.3). Use synthetic test data instead.";

    private static readonly HashSet<string> GitTreeReaders = ["log", "show", "diff"];

    /// <summary>The argv to run: <paramref name="argv"/>, possibly with exclusions appended; throws for a denied argument.</summary>
    public static IReadOnlyList<string> Apply(IReadOnlyList<string> argv, ResolvedPath workingDirectory, PathGuard guard)
    {
        ReadDenyList denied = guard.DeniedReads;
        string executable = argv[0];
        if (denied.IsEmpty || executable == "dotnet") return argv;
        string cwd = workingDirectory.RelativePath;
        foreach (string argument in argv.Skip(1))
            if (Candidates(executable, argument).Any(c => IsDenied(c, cwd, guard))) throw RpcErrors.PhiFixture(ArgumentMessage);
        return executable switch
        {
            "git" => Git(argv, workingDirectory, denied),
            "rg" => Rg(argv, cwd, denied),
            _ => argv,
        };
    }

    private static IEnumerable<string> Candidates(string executable, string argument)
    {
        yield return argument;
        if (argument.StartsWith("--", StringComparison.Ordinal))
        {
            int equals = argument.IndexOf('=');
            if (equals > 0) yield return argument[(equals + 1)..];
        }
        else if (argument.Length > 2 && argument[0] == '-')
        {
            yield return argument[2..];
        }
        if (executable != "git") yield break;
        for (int colon = argument.IndexOf(':'); colon >= 0; colon = argument.IndexOf(':', colon + 1))
            yield return argument[(colon + 1)..];
    }

    // Judged from the root (git <rev>:<path>) and from the working directory (plain path arguments).
    private static bool IsDenied(string candidate, string cwd, PathGuard guard)
    {
        if (Lexical(candidate) is not { } relative) return false;
        return guard.IsDenied(relative) || (cwd.Length > 0 && guard.IsDenied(cwd + "/" + relative));
    }

    private static string? Lexical(string candidate)
    {
        if (candidate.Contains('\\') || candidate.Any(char.IsControl)) return null;
        string[] segments = candidate.Split('/', StringSplitOptions.RemoveEmptyEntries).Where(s => s != ".").ToArray();
        return segments.Length == 0 || segments.Contains("..") ? null : string.Join('/', segments);
    }

    private static IReadOnlyList<string> Git(IReadOnlyList<string> argv, ResolvedPath workingDirectory, ReadDenyList denied)
    {
        if (argv.Count < 2 || !GitTreeReaders.Contains(argv[1])) return argv; // status lists names; blame reads one checked path
        List<string> arguments = argv.Skip(2).ToList();
        if (arguments.Contains("--follow"))
            throw RpcErrors.PhiFixture("git --follow is not available while a PHI-fixture deny-list is bound: git refuses it with the exclude pathspecs that keep denied files out of the output.");
        // -L<range>:<file> limits the output to one file (checked above), and git refuses pathspecs with it.
        if (arguments.Any(a => a.StartsWith("-L", StringComparison.Ordinal))) return argv;
        int separator = arguments.IndexOf("--");
        if (separator < 0 && arguments.Any(a => !a.StartsWith('-') && Exists(workingDirectory.FullPath, a)))
            throw RpcErrors.Invalid("Put paths after -- (for example: git log -p -- src/App): sandboxd appends exclude pathspecs while a PHI-fixture deny-list is bound");
        return [.. argv, .. separator < 0 ? ["--"] : Array.Empty<string>(), .. denied.GitExcludes()];
    }

    private static IReadOnlyList<string> Rg(IReadOnlyList<string> argv, string cwd, ReadDenyList denied)
    {
        List<string> arguments = argv.ToList();
        int separator = arguments.IndexOf("--");
        IEnumerable<string> options = arguments.Skip(1).Take(separator < 0 ? int.MaxValue : separator - 1);
        if (options.Any(a => a == "--follow" || (a.Length > 1 && a[0] == '-' && a[1] != '-' && a.Contains('L'))))
            throw RpcErrors.PhiFixture("rg --follow is not available while a PHI-fixture deny-list is bound: a symlink could lead into a denied folder.");
        // rg matches globs relative to its working directory, so the root-anchored patterns hold only from the root.
        if (cwd.Length > 0)
            throw RpcErrors.Invalid("Run rg from the workspace root and pass the folder as a path (for example: rg pattern src/App) while a PHI-fixture deny-list is bound");
        arguments.InsertRange(separator < 0 ? arguments.Count : separator, denied.RgExcludes());
        return arguments;
    }

    private static bool Exists(string workingDirectory, string argument)
    {
        string full = Path.Join(workingDirectory, argument);
        return File.Exists(full) || Directory.Exists(full);
    }
}
