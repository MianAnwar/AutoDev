using AutoDev.Contracts.Security;

namespace AutoDev.Policy.Directory;

/// <summary>The trusted public keys snapshotted into a gate (spec Section 4.6).</summary>
public interface ITrustedKeyProvider
{
    /// <summary>The keys of <paramref name="tenant"/>; an empty set fails every verification closed.</summary>
    Task<TrustedKeys> GetAsync(string tenant, CancellationToken cancellationToken);
}
