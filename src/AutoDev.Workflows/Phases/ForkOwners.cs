using AutoDev.Contracts;
using AutoDev.Contracts.Activities;

namespace AutoDev.Workflows.Phases;

/// <summary>
/// The bot organization that owns the per-repo forks AutoDev pushes to (spec Section 8.6, <c>ssi-autodev/{repo}</c>).
/// The routing policy names it (<see cref="RoutingDecision.ForkOwner"/>). Only a Local-mode worker may fall back to the
/// <c>{owner}-autodev</c> naming convention; in Production a missing owner is a policy fault, never a guess.
/// </summary>
public static class ForkOwners
{
    /// <summary>
    /// True in a Local-mode worker. <c>AddAutoDevWorkflowWorker</c> sets it once, before the worker starts, and nothing
    /// changes it afterwards, so workflow code may read it like a constant. Production workers leave it false.
    /// </summary>
    public static bool LocalFallback { get; internal set; }

    /// <summary>The fork owner for <paramref name="target"/>, or null when the policy names none and no fallback applies.</summary>
    public static string? For(RoutingDecision? routing, RepoId target, bool localFallback) =>
        routing?.ForkOwner is { Length: > 0 } owner ? owner
        : localFallback ? $"{target.Owner}-autodev"
        : null;
}
