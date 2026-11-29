using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Model;

namespace AutoDev.Data.KillSwitches;

/// <summary>Which engaged switches apply to a case (spec Section 8.7 scopes).</summary>
public static class KillSwitchScopes
{
    /// <summary>Filters <paramref name="active"/> to the switches whose scope covers the request.</summary>
    public static IReadOnlyList<KillSwitchState> Applicable(IEnumerable<KillSwitchState> active, ControlStateRequest request, string? model = null) =>
        active.Where(k => k.Scope.Kind switch
        {
            KillSwitchScopeKind.Global => true,
            KillSwitchScopeKind.Tenant => k.Scope.Value == request.Tenant,
            KillSwitchScopeKind.Repo => request.Repo is not null && k.Scope.Value == request.Repo.FullName(),
            KillSwitchScopeKind.Channel => request.ChannelKey is not null && k.Scope.Value == request.ChannelKey,
            KillSwitchScopeKind.AgentVersion => request.AgentVersion is not null && k.Scope.Value == request.AgentVersion,
            KillSwitchScopeKind.Model => model is not null && k.Scope.Value == model,
            _ => false,
        }).ToList();
}
