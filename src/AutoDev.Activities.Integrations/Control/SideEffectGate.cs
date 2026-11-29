using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Model;
using AutoDev.Data.KillSwitches;

namespace AutoDev.Activities.Integrations.Control;

/// <summary>
/// The K2 side-effect freeze at the gateway (spec Section 8.7): with K2 or above engaged for the tenant, channel, repo or
/// globally, chat and Jira writes are refused (<c>KillSwitchEngaged</c>), except status notices.
/// </summary>
public sealed class SideEffectGate(IKillSwitchStore killSwitches)
{
    /// <summary>Throws <c>KillSwitchEngaged</c> when a K2+ switch covers the write and it is not a status notice.</summary>
    public async Task EnsureAllowedAsync(string tenant, string? channelKey, RepoId? repo, bool statusNotice, CancellationToken cancellationToken = default)
    {
        if (statusNotice) return;
        IReadOnlyList<KillSwitchState> active = await killSwitches.GetActiveAsync(cancellationToken);
        if (KillSwitchScopes.Applicable(active, new ControlStateRequest(tenant, repo, channelKey)).Any(k => k.Level >= PauseLevel.K2))
            throw ActivityFailures.NonRetryable(ErrorTypes.KillSwitchEngaged);
    }
}
