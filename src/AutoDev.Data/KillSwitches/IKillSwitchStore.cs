using AutoDev.Contracts;
using AutoDev.Contracts.Activities;

namespace AutoDev.Data.KillSwitches;

/// <summary>
/// Durable kill-switch state and history (spec Section 8.7). App Configuration flags are the fast path read by every
/// gateway; this store is the record of who engaged what, and what the Governor and <c>GetControlState</c> consult.
/// </summary>
public interface IKillSwitchStore
{
    /// <summary>Engages a switch; engaging the same level and scope again returns the active one.</summary>
    Task<KillSwitchState> EngageAsync(KillSwitchEngagement engagement, CancellationToken cancellationToken = default);

    /// <summary>Releases an engaged switch (after the Resume rules were satisfied); false when it was not active.</summary>
    Task<bool> ReleaseAsync(string id, DateTimeOffset now, string? releasedByHash = null, CancellationToken cancellationToken = default);

    /// <summary>Every active switch.</summary>
    Task<IReadOnlyList<KillSwitchState>> GetActiveAsync(CancellationToken cancellationToken = default);
}
