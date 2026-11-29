using AutoDev.Contracts.Security;
using Microsoft.Extensions.Options;

namespace AutoDev.Policy.Directory;

/// <summary>Trusted keys from <c>AutoDev:Policy:TrustedKeys</c>, keyed by tenant.</summary>
// TODO(spec §4.6): read the keys from the same Key Vault source as GetTrustedKeys so rotation needs no config change.
public sealed class ConfiguredTrustedKeyProvider(IOptions<PolicyOptions> options) : ITrustedKeyProvider
{
    /// <inheritdoc />
    public Task<TrustedKeys> GetAsync(string tenant, CancellationToken cancellationToken) =>
        Task.FromResult(options.Value.TrustedKeys.TryGetValue(tenant, out List<TrustedKeyOptions>? keys)
            ? new TrustedKeys(keys.Select(k => k.ToKey()).ToList())
            : TrustedKeys.Empty);
}
