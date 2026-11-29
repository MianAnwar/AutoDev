using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Cases;

/// <summary>A kill-switch scope (spec Section 8.7): global, or a tenant, repo, channel, agent version or model.</summary>
/// <param name="Value">Null for <see cref="KillSwitchScopeKind.Global"/>; otherwise the tenant, <c>owner/name</c>, channel, version or model.</param>
public sealed record KillSwitchScope(KillSwitchScopeKind Kind, string? Value = null)
{
    /// <summary>The global scope.</summary>
    public static KillSwitchScope Global { get; } = new(KillSwitchScopeKind.Global);

    /// <summary><c>global</c> or <c>{kind}:{value}</c> in lower case kind, for example <c>repo:ssi/timekeeping-api</c>.</summary>
    public string Key() => Kind == KillSwitchScopeKind.Global ? "global" : $"{Kind.ToString().ToLowerInvariant()}:{Value}";
}
