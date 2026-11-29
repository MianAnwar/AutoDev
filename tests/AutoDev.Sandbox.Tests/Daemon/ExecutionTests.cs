extern alias sandboxd;

using System.Diagnostics;
using AutoDev.Sandbox.Tests.Support;
using sandboxd::AutoDev.Sandbox.Daemon.Execution;

namespace AutoDev.Sandbox.Tests.Daemon;

/// <summary>Process execution: argv only, cleared environment, timeouts with process-tree kill, output caps (spec Section 5.3).</summary>
public sealed class ExecutionTests : IDisposable
{
    private static readonly Dictionary<string, string> Env = new() { ["PATH"] = "/usr/bin:/bin" };
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task ArgumentsAreNeverInterpretedByAShell()
    {
        const string payload = "a; touch pwned && echo $(whoami) `id` | cat > out";
        ExecResult result = await Run("/usr/bin/echo", [payload], TimeSpan.FromSeconds(10), 1000);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(payload + "\n", result.Stdout);
        Assert.False(File.Exists(Path.Join(_temp.Path, "pwned")));
        Assert.False(File.Exists(Path.Join(_temp.Path, "out")));
    }

    [Fact]
    public async Task EnvironmentIsOnlyWhatWasGiven()
    {
        ExecResult result = await Run("/usr/bin/env", [], TimeSpan.FromSeconds(10), 1000);
        Assert.Equal("PATH=/usr/bin:/bin\n", result.Stdout);
    }

    [Fact]
    public async Task TimeoutKillsTheWholeProcessTree()
    {
        var clock = Stopwatch.StartNew();
        ExecResult result = await Run("/usr/bin/bash", ["-c", "sleep 60 & echo $!; wait"], TimeSpan.FromSeconds(1), 1000);
        Assert.True(result.TimedOut);
        Assert.Equal(-1, result.ExitCode);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20));
        int child = int.Parse(result.Stdout.Trim(), System.Globalization.CultureInfo.InvariantCulture);
        await WaitUntil(() => !Directory.Exists($"/proc/{child}") || File.ReadAllText($"/proc/{child}/stat").Contains(" Z ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OutputIsCappedButCounted()
    {
        ExecResult result = await Run("/usr/bin/seq", ["1", "100000"], TimeSpan.FromSeconds(20), 1000);
        Assert.Equal(0, result.ExitCode);
        Assert.True(result.Truncated);
        Assert.Equal(1000, result.Stdout.Length);
        Assert.True(result.OutputCharsTotal > 500_000);
    }

    [Fact]
    public async Task CancellationKillsAndThrows()
    {
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ProcessRunner.RunAsync(new ExecSpec("/usr/bin/sleep", ["60"], _temp.Path, Env, TimeSpan.FromMinutes(1), 1000), cancel.Token));
    }

    [Fact]
    public void LimitsAreClampedToTheCeilings()
    {
        EffectiveLimits limits = ExecLimitsPolicy.Clamp(new sandboxd::AutoDev.Sandbox.Protocol.ExecLimits { TimeoutSeconds = 7200, MaxOutputChars = 1_000_000 }, ExecLimitsPolicy.CommandMax);
        Assert.Equal(TimeSpan.FromMinutes(10), limits.Timeout);
        Assert.Equal(30_000, limits.MaxOutputChars);
        Assert.Equal(TimeSpan.FromSeconds(5), ExecLimitsPolicy.Clamp(new sandboxd::AutoDev.Sandbox.Protocol.ExecLimits { TimeoutSeconds = 5 }, ExecLimitsPolicy.CommandMax).Timeout);
    }

    private Task<ExecResult> Run(string file, string[] arguments, TimeSpan timeout, int maxChars) =>
        ProcessRunner.RunAsync(new ExecSpec(file, arguments, _temp.Path, Env, timeout, maxChars), TestContext.Current.CancellationToken);

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (int i = 0; i < 50 && !condition(); i++) await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.True(condition(), "The child process survived the tree kill");
    }
}
