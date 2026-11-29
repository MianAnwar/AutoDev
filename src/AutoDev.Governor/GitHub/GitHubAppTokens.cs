using AutoDev.GitHubApps;
using Octokit;

namespace AutoDev.Governor.GitHub;

/// <summary>
/// Installation tokens of the Governor App (spec Section 8.6): the App JWT comes from AutoDev.GitHubApps
/// (<see cref="GitHubAppJwt"/>, signed in Key Vault), and the installation token lasts 1 h and is refreshed at 50 min.
/// TODO(spec §8.6): narrow tokens per repository with <see cref="InstallationTokenProvider"/>. Today one installation-wide
/// token is used, because the team-membership reads are organization calls and that provider always narrows to one repository.
/// </summary>
public sealed class GitHubAppTokens(IGitHubAppJwtSigner signer, GovernorOptions options, TimeProvider time)
{
    private static readonly ProductHeaderValue Product = new("autodev-governor");
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _token;
    private DateTimeOffset _refreshAt;

    /// <summary>A cached installation token, refreshed 50 minutes after it was minted.</summary>
    public async Task<string> GetInstallationTokenAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(options.AppClientId)) throw new InvalidOperationException("AutoDev:Governor:AppClientId is not configured");
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            DateTimeOffset now = time.GetUtcNow();
            if (_token is not null && now < _refreshAt) return _token;
            string jwt = await GitHubAppJwt.CreateAsync(signer, options.AppClientId, now, cancellationToken).ConfigureAwait(false);
            var app = new GitHubClient(Product) { Credentials = new Credentials(jwt, AuthenticationType.Bearer) };
            AccessToken token = await app.GitHubApps.CreateInstallationToken(options.InstallationId).ConfigureAwait(false);
            _token = token.Token;
            _refreshAt = now + TimeSpan.FromMinutes(50);
            return _token;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>A client authenticated as the installation.</summary>
    public async Task<GitHubClient> CreateClientAsync(CancellationToken cancellationToken = default) =>
        new(Product) { Credentials = new Credentials(await GetInstallationTokenAsync(cancellationToken).ConfigureAwait(false)) };
}
