using System.Net;
using System.Text;
using AutoDev.Contracts;
using AutoDev.GitHubApps;
using Microsoft.Extensions.Options;
using Octokit;
using Temporalio.Exceptions;

namespace AutoDev.Sandbox.Controller.Repos;

/// <summary>
/// Production: <c>https://github.com/{owner}/{name}.git</c> through the egress proxy, authenticated with an installation
/// token of the Writer App narrowed to the one repository and <c>contents: read</c> (spec Sections 3.1 and 3.4 D11). Only
/// <c>repo-fetcher</c> holds it; it never reaches a pod or a model. The proxy and token travel in <c>GIT_CONFIG_*</c>
/// variables, never argv.
/// </summary>
public sealed class GitHubRepoRemote(IOptions<SandboxOptions> options, InstallationTokenProvider tokens) : IRepoRemote
{
    /// <summary>The named HTTP client that mints installation tokens (through <see cref="GitHubAppOptions.BaseAddress"/>).</summary>
    public const string HttpClientName = "autodev-repo-fetcher-github";

    /// <inheritdoc />
    public async Task<RepoRemoteAccess> GetAsync(RepoId repo, CancellationToken cancellationToken)
    {
        string token = await GetReadTokenAsync(repo, cancellationToken);
        string basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"x-access-token:{token}"));
        var environment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["GIT_ALLOW_PROTOCOL"] = "https",
            ["GIT_CONFIG_COUNT"] = "2",
            ["GIT_CONFIG_KEY_0"] = "http.extraHeader",
            ["GIT_CONFIG_VALUE_0"] = $"Authorization: Basic {basic}",
            ["GIT_CONFIG_KEY_1"] = "http.proxy",
            ["GIT_CONFIG_VALUE_1"] = options.Value.GitHubProxy?.ToString() ?? "",
        };
        return new RepoRemoteAccess($"https://github.com/{repo.Owner}/{repo.Name}.git", environment);
    }

    /// <summary>
    /// A <c>contents: read</c> installation token for <paramref name="repo"/> only, cached until 10 minutes before expiry
    /// (spec Section 8.6). A missing installation, a refused grant or an unknown repository is a non-retryable
    /// <c>GitHubAuth</c> or <c>GitHubNotFound</c>; rate limits and outages stay retryable.
    /// VERIFY(spec §3.4 D11): the Writer App's installation on the target org grants <c>contents: read</c>.
    /// </summary>
    public async Task<string> GetReadTokenAsync(RepoId repo, CancellationToken cancellationToken)
    {
        if (!options.Value.GitHubApp.Installations.ContainsKey(repo.Owner))
            throw new ApplicationFailureException("No GitHub App installation for the repository owner", errorType: ErrorTypes.GitHubNotFound, nonRetryable: true);
        try
        {
            return await tokens.GetTokenAsync(repo.Owner, repo.Name, GitHubTokenPermissions.ContentsRead, cancellationToken);
        }
        catch (ApiException e) when (e.StatusCode is HttpStatusCode.Unauthorized
            || e is ForbiddenException and not (RateLimitExceededException or SecondaryRateLimitExceededException or AbuseException))
        {
            throw new ApplicationFailureException("GitHub refused the read token", errorType: ErrorTypes.GitHubAuth, nonRetryable: true);
        }
        catch (ApiException e) when (e.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.UnprocessableEntity)
        {
            throw new ApplicationFailureException("The repository is not in the App installation", errorType: ErrorTypes.GitHubNotFound, nonRetryable: true);
        }
    }
}
