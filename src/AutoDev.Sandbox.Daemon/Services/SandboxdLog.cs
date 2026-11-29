using AutoDev.Observability;
using Microsoft.Extensions.Logging;

namespace AutoDev.Sandbox.Daemon.Services;

/// <summary>
/// <c>sandboxd</c> log events (8100 to 8199 in the Sandbox range of <c>LogEvents</c>, plus the shared 8002). Structured
/// metadata only: never file content, paths, patches, argv values beyond <c>argv[0]</c>, tokens or tool output (spec
/// Section 7.7).
/// </summary>
public static partial class SandboxdLog
{
    [LoggerMessage(EventId = 8100, EventName = "sandboxd.bound", Level = LogLevel.Information,
        Message = "Sandbox {SandboxId} bound to attempt {Attempt} in mode {Mode} with {DeniedReadGlobs} PHI-fixture deny-list patterns")]
    public static partial void Bound(ILogger logger, string sandboxId, int attempt, string mode, int deniedReadGlobs);

    /// <summary>
    /// A tool call refused by the PHI-fixture deny-list (<paramref name="outcome"/> <c>refused</c>, one path) or a
    /// <c>search_code</c> run that skipped denied files (<c>skipped</c>, their count); finding HYG-1.
    /// </summary>
    [LoggerMessage(EventId = LogEvents.Sandbox.PhiFixtureDenied, EventName = LogEventNames.SandboxPhiFixtureDenied, Level = LogLevel.Warning,
        Message = "PHI-fixture deny-list: {Rpc} {Outcome} {Paths} path(s)")]
    public static partial void PhiFixtureDenied(ILogger logger, string rpc, string outcome, int paths);

    [LoggerMessage(EventId = 8101, EventName = "sandboxd.call_rejected", Level = LogLevel.Warning,
        Message = "Call {Rpc} rejected with {StatusCode}")]
    public static partial void CallRejected(ILogger logger, string rpc, string statusCode);

    [LoggerMessage(EventId = 8102, EventName = "sandboxd.exec", Level = LogLevel.Information,
        Message = "Exec {Rpc} {Argv0} exited {ExitCode} (timed out {TimedOut}) in {DurationMs} ms")]
    public static partial void Exec(ILogger logger, string rpc, string argv0, int exitCode, bool timedOut, long durationMs);

    [LoggerMessage(EventId = 8103, EventName = "sandboxd.materialized", Level = LogLevel.Information,
        Message = "Workspace materialized at {HeadSha} with {Files} files")]
    public static partial void Materialized(ILogger logger, string headSha, long files);

    [LoggerMessage(EventId = 8104, EventName = "sandboxd.verify", Level = LogLevel.Information,
        Message = "Verify: build exit {BuildExitCode}, {Failed} of {Total} tests failed, {InfraDifferences} build-infrastructure differences")]
    public static partial void Verified(ILogger logger, int buildExitCode, int failed, int total, int infraDifferences);
}
