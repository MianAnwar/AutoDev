using AutoDev.Sandbox.Daemon.Execution;
using Microsoft.Extensions.Options;

namespace AutoDev.Sandbox.Daemon.Git;

/// <summary>
/// The pinned git binary with the hardening of spec Section 5.3: <c>GIT_CONFIG_NOSYSTEM=1</c>, no global config, an
/// empty <c>HOME</c>, no hooks or fsmonitor, the <c>file</c> transport only (bundles), and no pager. Diff commands
/// add <c>--no-ext-diff --no-textconv</c>, so drivers named in the repo's <c>.gitattributes</c> never run.
/// </summary>
public sealed class GitCli
{
    /// <summary>Patches and changesets above this size fail instead of being truncated.</summary>
    public const int MaxPatchBytes = 64 * 1024 * 1024;

    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(5);

    private static readonly string[] HardeningConfig =
    [
        "-c", "core.hooksPath=/dev/null",
        "-c", "core.fsmonitor=false",
        "-c", "core.pager=cat",
        "-c", "core.quotePath=false",
        "-c", "color.ui=false",
        "-c", "diff.noprefix=false",
        "-c", "diff.mnemonicPrefix=false",
    ];

    private readonly string _gitPath;
    private readonly Dictionary<string, string> _environment;

    /// <summary>Creates the runner over the configured git path.</summary>
    public GitCli(IOptions<SandboxdOptions> options)
    {
        SandboxdOptions o = options.Value;
        _gitPath = o.ToolPaths.TryGetValue("git", out string? git) ? git : "/usr/bin/git";
        string home = Path.Join(o.ScratchRoot, "git-home");
        Directory.CreateDirectory(home);
        _environment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["PATH"] = "/usr/bin:/bin",
            ["HOME"] = home,
            ["XDG_CONFIG_HOME"] = home,
            ["GIT_CONFIG_NOSYSTEM"] = "1",
            ["GIT_CONFIG_GLOBAL"] = "/dev/null",
            ["GIT_TERMINAL_PROMPT"] = "0",
            ["GIT_ALLOW_PROTOCOL"] = "file",
            ["GIT_OPTIONAL_LOCKS"] = "0",
            ["LC_ALL"] = "C",
        };
    }

    /// <summary>Runs git in <paramref name="workingDirectory"/> and returns the raw result.</summary>
    /// <param name="indexFile">A temporary index (<c>GIT_INDEX_FILE</c>), so the real index is never touched.</param>
    /// <param name="binaryStdout">Capture stdout as bytes up to <see cref="MaxPatchBytes"/>.</param>
    public Task<ExecResult> RunAsync(
        string workingDirectory,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken,
        string? indexFile = null,
        bool binaryStdout = false,
        byte[]? standardInput = null)
    {
        Dictionary<string, string> environment = _environment;
        if (indexFile is not null) environment = new Dictionary<string, string>(_environment, StringComparer.Ordinal) { ["GIT_INDEX_FILE"] = indexFile };
        var spec = new ExecSpec(
            _gitPath,
            [.. HardeningConfig, .. arguments],
            workingDirectory,
            environment,
            DefaultTimeout,
            binaryStdout ? ExecLimitsPolicy.MaxOutputChars : MaxPatchBytes,
            binaryStdout ? MaxPatchBytes : 0,
            standardInput);
        return ProcessRunner.RunAsync(spec, cancellationToken);
    }

    /// <summary>Runs git and returns stdout; a non-zero exit or truncation is INTERNAL (details stay in the pod).</summary>
    public async Task<string> RunCheckedAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken cancellationToken, string? indexFile = null)
    {
        ExecResult result = await RunAsync(workingDirectory, arguments, cancellationToken, indexFile);
        if (result.ExitCode != 0 || result.Truncated) throw RpcErrors.Internal($"git {arguments[0]} failed");
        return result.Stdout;
    }

    /// <summary>Runs git and returns stdout bytes (patches); a non-zero exit or truncation is INTERNAL.</summary>
    public async Task<byte[]> RunBinaryCheckedAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken cancellationToken, string? indexFile = null)
    {
        ExecResult result = await RunAsync(workingDirectory, arguments, cancellationToken, indexFile, binaryStdout: true);
        if (result.ExitCode != 0 || result.Truncated) throw RpcErrors.Internal($"git {arguments[0]} failed");
        return result.StdoutBytes!;
    }
}
