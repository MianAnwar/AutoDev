using AutoDev.Contracts;
using AutoDev.Contracts.Model;
using AutoDev.Policy.Rules;

namespace AutoDev.Policy.Evaluation;

/// <summary>The routing decision before it is written as <c>policy.routing</c>.</summary>
/// <param name="ForkOwner">The bot organization of the repo's fork (Section 8.6); null when out of scope or not named.</param>
public sealed record RouteOutcome(
    bool InScope,
    string? OutOfScopeReason,
    AutonomyLevel Autonomy,
    RepoRule? Repo,
    string? Component,
    IReadOnlyList<string> Lobs,
    bool SecuritySensitive,
    ChannelRef? AppSecChannel,
    ChannelRef? ShadowChannel,
    string? OwningTeamPointer,
    string? ForkOwner = null);
