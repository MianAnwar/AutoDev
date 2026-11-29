using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using AutoDev.Edge.Security.Signer;
using AutoDev.Edge.Security.Signing;

namespace AutoDev.Portal.Actions;

/// <summary>Where the portal gets the actor-token public keys to pre-check <c>ResumeRules</c> before sending Updates.</summary>
public interface ITrustedKeySource
{
    /// <summary>The keys that verify actor tokens.</summary>
    Task<TrustedKeys> GetActorKeysAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Local mode with the run's shared keys (<see cref="LocalSigningKeys"/>): the approval signer's public half from
/// <c>AutoDev:LocalKeys:ActorToken</c>, read once at start-up.
/// </summary>
public sealed class LocalKeysTrustedKeySource(IConfiguration config, TimeProvider time) : ITrustedKeySource
{
    private readonly TrustedKeys _keys = new(LocalSigningKeys.PublicKeys(config, time.GetUtcNow().AddDays(-1), time.GetUtcNow().AddYears(1))
        .Where(k => k.Purpose == KeyPurpose.ActorToken).ToList());

    /// <inheritdoc />
    public Task<TrustedKeys> GetActorKeysAsync(CancellationToken cancellationToken = default) => Task.FromResult(_keys);
}

/// <summary>Local mode without shared keys: the signer publishes its generated key on <c>/v1/keys</c>.</summary>
public sealed class SignerTrustedKeySource(IApprovalSignerClient signer) : ITrustedKeySource
{
    /// <inheritdoc />
    public Task<TrustedKeys> GetActorKeysAsync(CancellationToken cancellationToken = default) => signer.GetActorKeysAsync(cancellationToken);
}

/// <summary>Production: not built yet; the trusted-key store read by <c>GetTrustedKeys</c> (G2) is the source to use.</summary>
public sealed class UnbuiltTrustedKeySource : ITrustedKeySource
{
    /// <inheritdoc />
    public Task<TrustedKeys> GetActorKeysAsync(CancellationToken cancellationToken = default) =>
        throw new NotImplementedException("TODO(spec §4.6): read actor-token keys from the trusted-key store used by GetTrustedKeys");
}
