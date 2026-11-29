using AutoDev.Sandbox.Protocol;

namespace AutoDev.Sandbox.Daemon.Execution;

/// <summary>Effective limits for one execution.</summary>
public sealed record EffectiveLimits(TimeSpan Timeout, int MaxOutputChars);

/// <summary>
/// Clamps caller-supplied <see cref="ExecLimits"/>: <c>sandboxd</c> enforces its ceilings even if the caller asks for more
/// (<c>sandboxd.proto</c>; spec Section 5.3: <c>run_command</c> 10 minutes, 30,000 characters).
/// </summary>
public static class ExecLimitsPolicy
{
    /// <summary>The output cap per stream.</summary>
    public const int MaxOutputChars = 30_000;

    /// <summary><c>run_command</c>: at most 600 s.</summary>
    public static readonly TimeSpan CommandMax = TimeSpan.FromMinutes(10);

    /// <summary><c>run_build</c>, <c>run_tests</c> and <c>run_format</c>.</summary>
    public static readonly TimeSpan BuildMax = TimeSpan.FromMinutes(20);

    /// <summary>Controller-driven <c>dotnet restore</c>.</summary>
    public static readonly TimeSpan RestoreMax = TimeSpan.FromMinutes(15);

    /// <summary>A whole verification run (build plus tests), inside the 60-minute activity (spec Section 10.6).</summary>
    public static readonly TimeSpan VerifyMax = TimeSpan.FromMinutes(45);

    /// <summary>The requested limits, or <paramref name="ceiling"/>, whichever is lower.</summary>
    public static EffectiveLimits Clamp(ExecLimits? requested, TimeSpan ceiling)
    {
        TimeSpan timeout = requested is { TimeoutSeconds: > 0 } ? TimeSpan.FromSeconds(requested.TimeoutSeconds) : ceiling;
        int chars = requested is { MaxOutputChars: > 0 } ? requested.MaxOutputChars : MaxOutputChars;
        return new EffectiveLimits(timeout < ceiling ? timeout : ceiling, Math.Min(chars, MaxOutputChars));
    }
}
