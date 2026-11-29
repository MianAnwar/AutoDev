using AutoDev.Contracts.Activities;

namespace AutoDev.Agents.Sandbox;

/// <summary>
/// Makes the agent run's sandbox accept this activity attempt (spec Section 5.4 Resume). The first attempt uses the pod
/// that <c>AcquireSandbox</c> bound. A retried attempt re-acquires: the sandbox is rebuilt from the base SHA plus the
/// checkpoint's <c>agent.workspace_patch</c> and bound to the new attempt (<see cref="SandboxAttemptApi"/>).
/// </summary>
public interface ISandboxBinder
{
    /// <summary>
    /// The lease bound to <c>request.NewAttempt</c>: <c>request.PreviousLease</c> when it already is, else a re-acquired
    /// one. A stale attempt throws <see cref="Harness.StaleAttemptException"/>; see <see cref="SandboxAttempts"/>.
    /// </summary>
    Task<SandboxLease> BindAsync(SandboxReacquireRequest request, CancellationToken ct);
}
