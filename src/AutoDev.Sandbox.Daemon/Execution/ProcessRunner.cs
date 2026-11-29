using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using AutoDev.Sandbox.Protocol;

namespace AutoDev.Sandbox.Daemon.Execution;

/// <summary>One process to run: an absolute executable and an argv list, never a shell command line.</summary>
/// <param name="MaxOutputChars">Cap per stream for text capture (tool output: at most 30,000 characters).</param>
/// <param name="MaxStdoutBytes">When above zero, stdout is captured as raw bytes up to this cap (git patches).</param>
/// <param name="StandardInput">Bytes written to stdin before it is closed; stdin is always closed.</param>
public sealed record ExecSpec(
    string FileName,
    IReadOnlyList<string> Arguments,
    string WorkingDirectory,
    IReadOnlyDictionary<string, string> Environment,
    TimeSpan Timeout,
    int MaxOutputChars,
    int MaxStdoutBytes = 0,
    byte[]? StandardInput = null);

/// <summary>The outcome of one process.</summary>
/// <param name="StdoutBytes">Raw stdout when <see cref="ExecSpec.MaxStdoutBytes"/> was set.</param>
public sealed record ExecResult(
    int ExitCode,
    string Stdout,
    string Stderr,
    bool Truncated,
    bool TimedOut,
    long DurationMs,
    long OutputCharsTotal,
    byte[]? StdoutBytes = null)
{
    /// <summary>The proto reply.</summary>
    public ExecReply ToReply() => new()
    {
        ExitCode = ExitCode,
        Stdout = Stdout,
        Stderr = Stderr,
        Truncated = Truncated,
        TimedOut = TimedOut,
        DurationMs = DurationMs,
        OutputCharsTotal = OutputCharsTotal,
    };
}

/// <summary>
/// Runs a process the way the sandbox requires (spec Sections 5.3 and 9.1): argv only through
/// <see cref="ProcessStartInfo.ArgumentList"/> (no shell, so <c>;</c>, <c>|</c> and <c>$(...)</c> are plain text), a
/// cleared environment, stdin closed, a wall-clock timeout, per-stream output caps that keep draining the pipes, and a
/// process-tree kill on timeout or cancellation.
/// </summary>
public static class ProcessRunner
{
    private static readonly TimeSpan DrainGrace = TimeSpan.FromSeconds(5);

    /// <summary>Runs <paramref name="spec"/>; cancellation kills the process tree and rethrows.</summary>
    public static async Task<ExecResult> RunAsync(ExecSpec spec, CancellationToken cancellationToken)
    {
        var info = new ProcessStartInfo(spec.FileName)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = spec.WorkingDirectory,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (string argument in spec.Arguments) info.ArgumentList.Add(argument);
        info.Environment.Clear();
        foreach ((string key, string value) in spec.Environment) info.Environment[key] = value;

        var stopwatch = Stopwatch.StartNew();
        using var process = new Process { StartInfo = info };
        try
        {
            process.Start();
        }
        catch (Win32Exception)
        {
            throw RpcErrors.Precondition("The executable is not available in the sandbox");
        }

        Task<Captured> stdout = spec.MaxStdoutBytes > 0
            ? CaptureBytesAsync(process.StandardOutput.BaseStream, spec.MaxStdoutBytes)
            : CaptureTextAsync(process.StandardOutput, spec.MaxOutputChars);
        Task<Captured> stderr = CaptureTextAsync(process.StandardError, spec.MaxOutputChars);
        await WriteStandardInputAsync(process, spec.StandardInput);

        using var timeout = new CancellationTokenSource(spec.Timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        bool timedOut = false;
        try
        {
            await process.WaitForExitAsync(linked.Token);
        }
        catch (OperationCanceledException)
        {
            timedOut = timeout.IsCancellationRequested;
            KillTree(process);
            await process.WaitForExitAsync(CancellationToken.None).WaitAsync(DrainGrace, CancellationToken.None).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (!timedOut) cancellationToken.ThrowIfCancellationRequested();
        }

        // A grandchild that escaped the tree kill could hold a pipe open; never wait on it for long.
        await Task.WhenAll((Task)stdout, stderr).WaitAsync(DrainGrace, CancellationToken.None).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        Captured output = stdout.IsCompletedSuccessfully ? stdout.Result : Captured.Lost;
        Captured errors = stderr.IsCompletedSuccessfully ? stderr.Result : Captured.Lost;
        return new ExecResult(
            ExitCode: timedOut || !process.HasExited ? -1 : process.ExitCode,
            Stdout: output.Text,
            Stderr: errors.Text,
            Truncated: output.Truncated || errors.Truncated,
            TimedOut: timedOut,
            DurationMs: stopwatch.ElapsedMilliseconds,
            OutputCharsTotal: output.Total + errors.Total,
            StdoutBytes: spec.MaxStdoutBytes > 0 ? output.Bytes : null);
    }

    private static async Task WriteStandardInputAsync(Process process, byte[]? input)
    {
        try
        {
            if (input is { Length: > 0 }) await process.StandardInput.BaseStream.WriteAsync(input);
            process.StandardInput.Close();
        }
        catch (IOException)
        {
            // The process exited without reading its input.
        }
    }

    private static void KillTree(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // Already exited.
        }
    }

    private static async Task<Captured> CaptureTextAsync(StreamReader reader, int maxChars)
    {
        var text = new StringBuilder();
        var buffer = new char[8192];
        long total = 0;
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory())) > 0)
        {
            total += read;
            int room = maxChars - text.Length;
            if (room > 0) text.Append(buffer, 0, Math.Min(room, read));
        }
        return new Captured(text.ToString(), null, total, total > maxChars);
    }

    private static async Task<Captured> CaptureBytesAsync(Stream stream, int maxBytes)
    {
        using var bytes = new MemoryStream();
        var buffer = new byte[65536];
        long total = 0;
        int read;
        while ((read = await stream.ReadAsync(buffer.AsMemory())) > 0)
        {
            total += read;
            int room = maxBytes - (int)bytes.Length;
            if (room > 0) bytes.Write(buffer, 0, Math.Min(room, read));
        }
        return new Captured("", bytes.ToArray(), total, total > maxBytes);
    }

    private sealed record Captured(string Text, byte[]? Bytes, long Total, bool Truncated)
    {
        public static readonly Captured Lost = new("", [], 0, true);
    }
}
