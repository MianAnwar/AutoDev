using Microsoft.Extensions.Options;

namespace AutoDev.Sandbox.Daemon.Execution;

/// <summary>The outcome of a test run: the process result, parsed TRX results and the TRX files.</summary>
public sealed record TestRun(ExecResult Exec, TestRunSummary Summary, IReadOnlyList<string> TrxFiles);

/// <summary>
/// Runs the execute tools (spec Section 5.3): <c>run_build</c>, <c>run_tests(filter)</c>, <c>run_format</c>,
/// <c>run_command(argv)</c> and the controller's <c>dotnet restore</c>. Executables come from configured absolute paths;
/// the environment is rebuilt from scratch (no inherited variables, no build servers that outlive the call), and
/// packages are already restored, so builds run with <c>--no-restore</c> under deny-all egress.
/// </summary>
public sealed class ToolRunner
{
    private readonly SandboxdOptions _options;
    private readonly Dictionary<string, string> _environment;

    /// <summary>Creates the runner and its fixed environment.</summary>
    public ToolRunner(IOptions<SandboxdOptions> options)
    {
        _options = options.Value;
        string home = Path.Join(_options.ScratchRoot, "home");
        string temp = Path.Join(_options.ScratchRoot, "tmp");
        Directory.CreateDirectory(home);
        Directory.CreateDirectory(temp);
        _environment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["PATH"] = "/usr/local/bin:/usr/bin:/bin",
            ["HOME"] = home,
            ["TMPDIR"] = temp,
            ["LANG"] = "C.UTF-8",
            ["DOTNET_CLI_HOME"] = home,
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
            ["DOTNET_NOLOGO"] = "1",
            ["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1",
            // No MSBuild node reuse or compiler server: nothing may outlive the call and escape the process-tree kill.
            ["MSBUILDDISABLENODEREUSE"] = "1",
            ["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0",
            ["UseSharedCompilation"] = "false",
            ["GIT_CONFIG_NOSYSTEM"] = "1",
            ["GIT_CONFIG_GLOBAL"] = "/dev/null",
            ["GIT_TERMINAL_PROMPT"] = "0",
            ["GIT_PAGER"] = "cat",
            ["PAGER"] = "cat",
        };
        if (!string.IsNullOrEmpty(_options.NuGetPackagesRoot)) _environment["NUGET_PACKAGES"] = _options.NuGetPackagesRoot;
    }

    /// <summary>The fixed tool environment.</summary>
    public IReadOnlyDictionary<string, string> Environment => _environment;

    /// <summary><c>run_command(argv)</c>: <paramref name="argv"/> must already pass <see cref="CommandAllowlist"/>.</summary>
    public Task<ExecResult> RunCommandAsync(IReadOnlyList<string> argv, string workingDirectory, EffectiveLimits limits, CancellationToken cancellationToken) =>
        RunAsync(argv[0], argv.Skip(1).ToList(), workingDirectory, limits, cancellationToken);

    /// <summary><c>run_build</c>.</summary>
    public Task<ExecResult> BuildAsync(EffectiveLimits limits, CancellationToken cancellationToken) =>
        RunAsync("dotnet", WithTarget("build", "--no-restore", "--nologo"), _options.WorkspaceRoot, limits, cancellationToken);

    /// <summary><c>run_format</c>.</summary>
    public Task<ExecResult> FormatAsync(EffectiveLimits limits, CancellationToken cancellationToken) =>
        RunAsync("dotnet", WithTarget("format", "--no-restore"), _options.WorkspaceRoot, limits, cancellationToken);

    /// <summary>
    /// Controller-driven <c>dotnet restore</c> against the mirror, in locked mode where lock files exist (spec Section 3.1).
    /// </summary>
    public Task<ExecResult> RestoreAsync(bool lockedMode, EffectiveLimits limits, CancellationToken cancellationToken)
    {
        List<string> arguments = WithTarget("restore", "--nologo");
        if (lockedMode && HasLockFiles()) arguments.Add("--locked-mode");
        if (!string.IsNullOrEmpty(_options.RestoreConfigFile)) arguments.AddRange(["--configfile", _options.RestoreConfigFile]);
        return RunAsync("dotnet", arguments, _options.WorkspaceRoot, limits, cancellationToken);
    }

    /// <summary><c>run_tests(filter)</c>: one TRX per test project in a fresh results folder, parsed and aggregated.</summary>
    public async Task<TestRun> TestAsync(string filter, EffectiveLimits limits, CancellationToken cancellationToken)
    {
        if (filter.Length > 2000 || filter.Any(char.IsControl)) throw RpcErrors.Invalid("Invalid test filter");
        string results = Path.Join(_options.ScratchRoot, "trx", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(results);
        // TODO(spec §5.3): Microsoft.Testing.Platform projects take --report-trx instead of the VSTest logger.
        List<string> arguments = WithTarget("test", "--no-restore", "--nologo", "--logger", "trx", "--results-directory", results);
        if (filter.Length > 0) arguments.AddRange(["--filter", filter]);
        ExecResult exec = await RunAsync("dotnet", arguments, _options.WorkspaceRoot, limits, cancellationToken);

        TestRunSummary summary = TestRunSummary.Empty;
        string[] trxFiles = Directory.GetFiles(results, "*.trx", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToArray();
        foreach (string trx in trxFiles)
        {
            await using FileStream stream = File.OpenRead(trx);
            summary = summary.Add(TrxParser.Parse(stream));
        }
        return new TestRun(exec, summary, trxFiles);
    }

    private async Task<ExecResult> RunAsync(string executable, IReadOnlyList<string> arguments, string workingDirectory, EffectiveLimits limits, CancellationToken cancellationToken)
    {
        if (!_options.ToolPaths.TryGetValue(executable, out string? path) || !Path.IsPathRooted(path))
            throw RpcErrors.Precondition("The executable is not configured in the sandbox");
        var spec = new ExecSpec(path, arguments, workingDirectory, _environment, limits.Timeout, limits.MaxOutputChars);
        return await ProcessRunner.RunAsync(spec, cancellationToken);
    }

    private List<string> WithTarget(string subcommand, params string[] options)
    {
        List<string> arguments = [subcommand];
        if (!string.IsNullOrEmpty(_options.BuildTarget)) arguments.Add(_options.BuildTarget);
        arguments.AddRange(options);
        return arguments;
    }

    private bool HasLockFiles() =>
        Directory.EnumerateFiles(_options.WorkspaceRoot, "packages.lock.json",
            new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }).Any();
}
