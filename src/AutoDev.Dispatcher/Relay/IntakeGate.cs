using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Model;
using AutoDev.Data.KillSwitches;

namespace AutoDev.Dispatcher.Relay;

/// <summary>
/// K1 intake pause (spec Section 8.7): new cases queue while a switch at K1 or above covers the tenant, the channel or
/// everything; running cases continue. The switch record is read from <see cref="IKillSwitchStore"/>.
/// TODO(spec §8.7): the App Configuration flag is the fast path (30 s refresh, K2 assumed after 5 min unreachable); the
/// flag client (Microsoft.FeatureManagement with App Configuration) is not wired, so the durable store is read instead.
/// </summary>
public sealed class IntakeGate(IKillSwitchStore switches)
{
    /// <summary>The channel scope key: <c>{slack|teams}:{workspace}/{channel}</c>, the thread key without its thread.</summary>
    public static string ChannelKey(ChannelRef channel)
    {
        string threadKey = channel.ThreadKey();
        return threadKey[..threadKey.LastIndexOf('/')];
    }

    /// <summary>True when intake is paused for <paramref name="channel"/> of <paramref name="tenant"/>.</summary>
    public async Task<bool> IsPausedAsync(string tenant, ChannelRef channel, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<KillSwitchState> active = await switches.GetActiveAsync(cancellationToken).ConfigureAwait(false);
        return KillSwitchScopes.Applicable(active, new ControlStateRequest(tenant, ChannelKey: ChannelKey(channel))).Any(k => k.Level >= PauseLevel.K1);
    }
}
