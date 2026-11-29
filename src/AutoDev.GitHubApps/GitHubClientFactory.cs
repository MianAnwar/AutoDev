using Octokit;
using Octokit.Internal;

namespace AutoDev.GitHubApps;

/// <summary>
/// Builds Octokit clients that reach GitHub only through <see cref="GitHubAppOptions.BaseAddress"/> (the
/// <c>autodev-github-proxy</c>, spec Sections 3.1 and 8.6), authenticated with a repository-scoped installation token.
/// </summary>
public sealed class GitHubClientFactory(GitHubAppOptions options, InstallationTokenProvider tokens, Func<HttpMessageHandler> handlerFactory)
{
    /// <summary>The User-Agent product.</summary>
    public static readonly ProductHeaderValue Product = new("autodev", "1.0");

    /// <summary>A client whose token covers <paramref name="owner"/>/<paramref name="repo"/> only.</summary>
    public async Task<IGitHubClient> ForRepositoryAsync(string owner, string repo, CancellationToken cancellationToken = default)
    {
        string token = await tokens.GetTokenAsync(owner, repo, cancellationToken).ConfigureAwait(false);
        var connection = new Connection(Product, options.BaseAddress, new InMemoryCredentialStore(new Credentials(token)),
            new HttpClientAdapter(handlerFactory), new SimpleJsonSerializer());
        return new GitHubClient(connection);
    }
}
