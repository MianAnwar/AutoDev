using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Model;
using AutoDev.Data.KillSwitches;

namespace AutoDev.Agents.Harness;

/// <summary>Checks K3 (agent stop) and K4 before each turn (spec Sections 5.4 step 1 and 8.7), by tenant, repo, agent version or model.</summary>
public sealed class KillSwitchGate(IKillSwitchStore store)
{
    /// <summary>True when an applicable K3 or K4 switch is engaged.</summary>
    public async Task<bool> AgentsStoppedAsync(string tenant, RepoId repo, string agentVersion, CancellationToken ct)
    {
        IReadOnlyList<KillSwitchState> active = await store.GetActiveAsync(ct);
        return KillSwitchScopes.Applicable(active, new ControlStateRequest(tenant, repo, AgentVersion: agentVersion), AgentCatalog.Model)
            .Any(k => k.Level >= PauseLevel.K3);
    }
}
