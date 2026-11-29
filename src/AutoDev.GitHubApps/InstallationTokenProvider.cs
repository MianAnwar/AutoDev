using System.Collections.Concurrent;
using System.Text.Json;
using Octokit;
using Octokit.Internal;

namespace AutoDev.GitHubApps;

/// <summary>
/// Mints installation tokens narrowed to one repository and, optionally, to a permission set, and caches them until 10
/// minutes before expiry (spec Section 8.6: valid 1 h, refreshed at 50 min, narrowed by repository and permissions).
/// Tokens are never logged, persisted or passed to a model or sandbox.
/// </summary>
public sealed class InstallationTokenProvider(GitHubAppOptions options, IGitHubAppJwtSigner signer, Func<HttpMessageHandler> handlerFactory, TimeProvider time)
{
    /// <summary>Refresh this long before the token expires.</summary>
    public static readonly TimeSpan RefreshBefore = TimeSpan.FromMinutes(10);

    private readonly ConcurrentDictionary<(long Installation, string Repo, string Permissions), AccessToken> _cache = new();
    private readonly SemaphoreSlim _mint = new(1, 1);

    /// <summary>A token for <paramref name="owner"/>/<paramref name="repo"/> with the installation's permissions, from the cache when still fresh.</summary>
    public Task<string> GetTokenAsync(string owner, string repo, CancellationToken cancellationToken = default) =>
        GetTokenAsync(owner, repo, GitHubTokenPermissions.Installation, cancellationToken);

    /// <summary>
    /// A token for <paramref name="owner"/>/<paramref name="repo"/> narrowed to <paramref name="permissions"/>, from the
    /// cache when still fresh. Each permission set is cached separately, so a narrowed token is never served for a wider request.
    /// </summary>
    public async Task<string> GetTokenAsync(string owner, string repo, GitHubTokenPermissions permissions, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        if (!options.Installations.TryGetValue(owner, out long installationId))
            throw new InvalidOperationException("No GitHub App installation is configured for the repository owner");
        var key = (installationId, repo.ToLowerInvariant(), permissions.Key);
        if (_cache.TryGetValue(key, out AccessToken? cached) && cached.ExpiresAt - RefreshBefore > time.GetUtcNow()) return cached.Token;

        await _mint.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_cache.TryGetValue(key, out cached) && cached.ExpiresAt - RefreshBefore > time.GetUtcNow()) return cached.Token;
            AccessToken minted = await MintAsync(installationId, repo, permissions, cancellationToken).ConfigureAwait(false);
            _cache[key] = minted;
            return minted.Token;
        }
        finally
        {
            _mint.Release();
        }
    }

    private async Task<AccessToken> MintAsync(long installationId, string repo, GitHubTokenPermissions permissions, CancellationToken cancellationToken)
    {
        string jwt = await GitHubAppJwt.CreateAsync(signer, options.ClientId, time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        var connection = new Connection(GitHubClientFactory.Product, options.BaseAddress,
            new InMemoryCredentialStore(new Credentials(jwt, AuthenticationType.Bearer)), new HttpClientAdapter(handlerFactory), new SimpleJsonSerializer());
        // Narrowed to the one repository the activity touches and, when asked, to a permission set (Section 8.6).
        // Pre-serialized so the body is sent as-is.
        string body = permissions.IsNarrowed
            ? JsonSerializer.Serialize(new { repositories = new[] { repo }, permissions = permissions.Grants })
            : JsonSerializer.Serialize(new { repositories = new[] { repo } });
        IApiResponse<AccessToken> response = await connection.Post<AccessToken>(
            new Uri($"app/installations/{installationId}/access_tokens", UriKind.Relative), body, "application/vnd.github+json", "application/json",
            cancellationToken).ConfigureAwait(false);
        return response.Body;
    }
}
