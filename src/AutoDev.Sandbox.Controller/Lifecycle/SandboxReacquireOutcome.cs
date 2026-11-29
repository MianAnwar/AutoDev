using AutoDev.Contracts.Activities;

namespace AutoDev.Sandbox.Controller.Lifecycle;

/// <summary>
/// The result of <see cref="SandboxLifecycle.ReacquireAsync"/>: the lease bound to the new attempt, or a
/// <see cref="SandboxAttemptApi"/> refusal code. Refusals are business outcomes, never exceptions.
/// </summary>
public sealed record SandboxReacquireOutcome(SandboxLease? Lease, string? Refusal)
{
    /// <summary>The run's sandbox is bound to the new attempt.</summary>
    public static SandboxReacquireOutcome Bound(SandboxLease lease) => new(lease, null);

    /// <summary>Refused with <paramref name="code"/> (<c>run_mismatch</c> or <c>stale_attempt</c>).</summary>
    public static SandboxReacquireOutcome Refused(string code) => new(null, code);
}
