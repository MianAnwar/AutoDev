using Azure.Core;
using Azure.Security.KeyVault.Secrets;
using Microsoft.Extensions.Options;

namespace AutoDev.Activities.FinOps;

/// <summary>
/// Reads the Admin key from its Key Vault secret on every use (no cache, so every use is a vault read the PIM and
/// diagnostic logs see) with the <c>autodev-finops</c> workload identity.
/// </summary>
public sealed class KeyVaultAdminKeyProvider(IOptions<FinOpsOptions> options, TokenCredential credential) : IAdminKeyProvider
{
    /// <inheritdoc />
    public async Task<string> GetAsync(string tenant, CancellationToken cancellationToken = default)
    {
        Uri secretUri = options.Value.AdminKeySecrets.TryGetValue(tenant, out Uri? uri) ? uri : throw new InvalidOperationException("No Admin key secret for the tenant");
        var id = new KeyVaultSecretIdentifier(secretUri);
        KeyVaultSecret secret = (await new SecretClient(id.VaultUri, credential).GetSecretAsync(id.Name, id.Version, cancellationToken).ConfigureAwait(false)).Value;
        return secret.Value;
    }
}
