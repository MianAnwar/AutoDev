using AutoDev.Observability;
using Microsoft.Extensions.Logging;

namespace AutoDev.Sandbox.Controller.Logging;

/// <summary>
/// Sandbox controller log events (8200 to 8299 in the Sandbox range of <c>LogEvents</c>; 8000 and 8001 are the Section
/// 7.3 verification events). Metadata only: IDs, modes, counts and error type names (spec Section 7.7).
/// </summary>
public static partial class ControllerLog
{
    [LoggerMessage(EventId = 8200, EventName = "sandbox.acquired", Level = LogLevel.Information,
        Message = "Sandbox {SandboxId} ready for attempt {Attempt} in mode {Mode} after {Seconds:F1} s")]
    public static partial void Acquired(ILogger logger, string sandboxId, int attempt, string mode, double seconds);

    [LoggerMessage(EventId = 8201, EventName = "sandbox.acquire_failed", Level = LogLevel.Warning,
        Message = "Sandbox {SandboxId} failed to prepare ({ErrorType}); destroyed")]
    public static partial void AcquireFailed(ILogger logger, string sandboxId, string errorType);

    [LoggerMessage(EventId = 8202, EventName = "sandbox.released", Level = LogLevel.Information, Message = "Sandbox {SandboxId} released")]
    public static partial void Released(ILogger logger, string sandboxId);

    [LoggerMessage(EventId = 8203, EventName = "sandbox.reaped", Level = LogLevel.Warning, Message = "Sandbox {SandboxId} reaped after its TTL")]
    public static partial void Reaped(ILogger logger, string sandboxId);

    [LoggerMessage(EventId = 8204, EventName = "sandbox.reaper_failed", Level = LogLevel.Error, Message = "TTL reaper pass failed ({ErrorType})")]
    public static partial void ReaperFailed(ILogger logger, string errorType);

    [LoggerMessage(EventId = 8205, EventName = "sandbox.reacquired", Level = LogLevel.Information,
        Message = "Sandbox {SandboxId} re-acquired for attempt {Attempt}")]
    public static partial void Reacquired(ILogger logger, string sandboxId, int attempt);

    [LoggerMessage(EventId = 8206, EventName = "sandbox.reacquire_refused", Level = LogLevel.Warning,
        Message = "Re-acquire for attempt {Attempt} refused ({Code})")]
    public static partial void ReacquireRefused(ILogger logger, int attempt, string code);

    [LoggerMessage(EventId = 8207, EventName = "sandbox.attempt_api_denied", Level = LogLevel.Warning,
        Message = "Attempt API call refused: the caller is not the agent-runner")]
    public static partial void AttemptApiDenied(ILogger logger);

    [LoggerMessage(EventId = LogEvents.Sandbox.VerifyPassed, EventName = LogEventNames.VerifyPassed, Level = LogLevel.Information,
        Message = "Verification passed: {Total} tests, fail-to-pass {FailToPass}")]
    public static partial void VerifyPassed(ILogger logger, int total, bool failToPass);

    [LoggerMessage(EventId = LogEvents.Sandbox.VerifyFailed, EventName = LogEventNames.VerifyFailed, Level = LogLevel.Information,
        Message = "Verification failed: build {BuildPassed}, {Failed} of {Total} tests failed, build infrastructure changed {InfraChanged}")]
    public static partial void VerifyFailed(ILogger logger, bool buildPassed, int failed, int total, bool infraChanged);
}
