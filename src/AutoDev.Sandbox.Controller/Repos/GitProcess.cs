using System.Diagnostics;
using Microsoft.Extensions.Options;

namespace AutoDev.Sandbox.Controller.Repos;

/// <summary>The outcome of one git command.</summary>
public sealed record GitResult(int ExitCode, string Stdout, string Stderr);

/// <summary>A git command that failed; the message names the subcommand only (stderr may contain repo details).</summary>
public sealed class GitCommandException(string subcommand, int exitCode, string stderr)
    : Exception($"git {subcommand} failed with exit code {exitCode}")
{
    /// <summary>The captured stderr, for classification only; never logged or exported.</summary>
    public string Stderr { get; } = stderr;
}

/// <summary>
/// The pinned git of <c>repo-fetcher</c> (spec Section 3.1), run without a shell, with a cleared environment (no system
/// or global config, empty <c>HOME</c>, no hooks or prompts) plus the per-remote variables that carry the proxy and the
/// read-only credential. Credentials go through <c>GIT_CONFIG_*</c> variables, never argv, so they never show in a
/// process listing.
/// </summary>
public sealed class GitProcess(IOptions<SandboxOptions> options)
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(10);
    private static readonly string[] Hardening = ["-c", "core.hooksPath=/dev/null", "-c", "core.fsmonitor=false", "-c", "core.quotePath=false"];
    private readonly string _home = Directory.CreateTempSubdirectory("autodev-git-home-").FullName;

    /// <summary>Runs git; a timeout or cancellation kills the process tree.</summary>
    public async Task<GitResult> RunAsync(string? workingDirectory, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string>? environment, CancellationToken cancellationToken)
    {
        var info = new ProcessStartInfo(options.Value.GitPath)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = workingDirectory ?? _home,
        };
        foreach (string argument in Hardening.Concat(arguments)) info.ArgumentList.Add(argument);
        info.Environment.Clear();
        info.Environment["PATH"] = "/usr/bin:/bin";
        info.Environment["HOME"] = _home;
        info.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        info.Environment["GIT_CONFIG_GLOBAL"] = "/dev/null";
        info.Environment["GIT_TERMINAL_PROMPT"] = "0";
        info.Environment["GIT_ALLOW_PROTOCOL"] = "file";
        info.Environment["LC_ALL"] = "C";
        if (environment is not null)
            foreach ((string key, string value) in environment) info.Environment[key] = value;

        using var process = Process.Start(info) ?? throw new InvalidOperationException("git did not start");
        process.StandardInput.Close();
        Task<string> stdout = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        Task<string> stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(DefaultTimeout);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None);
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException($"git {arguments[0]} timed out");
        }
        return new GitResult(process.ExitCode, await stdout, await stderr);
    }

    /// <summary>Runs git and returns stdout; a non-zero exit throws <see cref="GitCommandException"/>.</summary>
    public async Task<string> RunCheckedAsync(string? workingDirectory, IReadOnlyList<string> arguments, CancellationToken cancellationToken, IReadOnlyDictionary<string, string>? environment = null)
    {
        GitResult result = await RunAsync(workingDirectory, arguments, environment, cancellationToken);
        return result.ExitCode == 0 ? result.Stdout : throw new GitCommandException(arguments[0], result.ExitCode, result.Stderr);
    }
}
