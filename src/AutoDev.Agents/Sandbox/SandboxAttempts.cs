using AutoDev.Agents.Harness;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using Temporalio.Exceptions;

namespace AutoDev.Agents.Sandbox;

/// <summary>
/// The attempt rules every <see cref="ISandboxBinder"/> applies, in process or before calling the controller
/// (spec Section 5.4; <see cref="SandboxAttemptApi"/>).
/// </summary>
public static class SandboxAttempts
{
    /// <summary>
    /// True when the previous lease already serves the attempt: <c>AcquireSandbox</c> bound the first attempt, or this
    /// attempt re-acquired before its last checkpoint.
    /// </summary>
    public static bool IsBound(SandboxReacquireRequest request) =>
        request.PreviousLease.RunId == request.AgentRunId && request.NewAttempt == request.PreviousLease.Attempt;

    /// <summary>
    /// Throws for a refusal code: <c>stale_attempt</c> as <see cref="StaleAttemptException"/> (a newer attempt owns the
    /// run), <c>run_mismatch</c> or anything else as a non-retryable <c>BadRequest</c>. Returns when it is null.
    /// </summary>
    public static void ThrowIfRefused(string? refusal)
    {
        if (refusal is null) return;
        if (refusal == SandboxAttemptApi.StaleAttempt) throw new StaleAttemptException("sandbox re-acquire");
        throw new ApplicationFailureException($"Sandbox re-acquire refused ({refusal})", errorType: ErrorTypes.BadRequest, nonRetryable: true);
    }

    /// <summary>Checks that a lease returned for <paramref name="request"/> is bound to its run and new attempt.</summary>
    public static SandboxLease Verified(SandboxReacquireRequest request, SandboxLease lease) =>
        lease.RunId == request.AgentRunId && lease.Attempt == request.NewAttempt
            ? lease
            : throw new InvalidDataException($"The re-acquired lease is bound to attempt {lease.Attempt}, not {request.NewAttempt}");
}
