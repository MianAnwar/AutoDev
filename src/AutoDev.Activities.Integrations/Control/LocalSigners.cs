using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;

namespace AutoDev.Activities.Integrations.Control;

/// <summary>
/// In Local mode, the lease-signal key is generated at start (never persisted) and its public half is published through
/// <c>GetTrustedKeys</c>; in Production the signer is the Key Vault key and its public key is configured.
/// </summary>
public sealed class LocalSigners(IEnumerable<ITokenSigner> signers, TimeProvider time)
{
    private readonly IReadOnlyList<TrustedKey> _keys = signers.OfType<EcdsaTokenSigner>()
        .Select(s => s.ToTrustedKey(time.GetUtcNow().AddDays(-1), time.GetUtcNow().AddYears(1))).ToList();

    /// <summary>The public keys of the in-process signers (empty in Production).</summary>
    public IReadOnlyList<TrustedKey> TrustedKeys => _keys;

    /// <summary>The signer for <paramref name="purpose"/>.</summary>
    public static ITokenSigner For(IEnumerable<ITokenSigner> signers, KeyPurpose purpose) =>
        signers.FirstOrDefault(s => s.Purpose == purpose) ?? throw new InvalidOperationException($"No signer for {purpose}");
}
