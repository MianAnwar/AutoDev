using System.Net.Http.Headers;
using System.Text;
using Azure.Core;
using Azure.Security.KeyVault.Secrets;
using Microsoft.Extensions.Options;

namespace AutoDev.Activities.Integrations.Jira;

/// <summary>
/// Adds Jira credentials to every request (spec Sections 3.1 and 9.4: secrets only in Key Vault, read with the worker's
/// workload identity). API-token auth reads the token from Key Vault and caches it for 30 minutes; Local reads it from
/// user-secrets. Credentials never reach logs, artifacts or models.
/// </summary>
public sealed class JiraAuthHandler(IOptions<JiraOptions> options, TokenCredential? credential, TimeProvider time) : DelegatingHandler
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(30);
    private readonly SemaphoreSlim _lock = new(1, 1);
    private (string Value, DateTimeOffset Until)? _apiToken;

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        JiraOptions o = options.Value;
        request.Headers.Authorization = o.Auth switch
        {
            // VERIFY(spec §3.1): Jira Cloud accepts Entra-issued tokens only through an Atlassian Guard or OAuth federation; the
            // conservative default is ApiToken.
            JiraAuthMode.Entra => new AuthenticationHeaderValue("Bearer", (await (credential ?? throw new InvalidOperationException("No TokenCredential"))
                .GetTokenAsync(new TokenRequestContext([o.EntraScope ?? throw new InvalidOperationException("AutoDev:Jira:EntraScope is required")]), cancellationToken)).Token),
            _ => new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{o.Email}:{await ApiTokenAsync(o, cancellationToken)}"))),
        };
        return await base.SendAsync(request, cancellationToken);
    }

    private async Task<string> ApiTokenAsync(JiraOptions o, CancellationToken cancellationToken)
    {
        if (o.ApiTokenSecret is null) return o.ApiToken ?? throw new InvalidOperationException("No Jira API token is configured");
        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (_apiToken is { } cached && cached.Until > time.GetUtcNow()) return cached.Value;
            var secretId = new KeyVaultSecretIdentifier(o.ApiTokenSecret);
            var client = new SecretClient(secretId.VaultUri, credential ?? throw new InvalidOperationException("No TokenCredential"));
            KeyVaultSecret secret = (await client.GetSecretAsync(secretId.Name, secretId.Version, cancellationToken)).Value;
            _apiToken = (secret.Value, time.GetUtcNow() + CacheFor);
            return secret.Value;
        }
        finally
        {
            _lock.Release();
        }
    }
}
