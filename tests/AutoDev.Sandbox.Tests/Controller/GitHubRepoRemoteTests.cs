using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AutoDev.Contracts;
using AutoDev.GitHubApps;
using AutoDev.Sandbox.Controller;
using AutoDev.Sandbox.Controller.Repos;
using AutoDev.Sandbox.Tests.Support;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Temporalio.Exceptions;

namespace AutoDev.Sandbox.Tests.Controller;

/// <summary>
/// <c>repo-fetcher</c>'s GitHub remote (spec Sections 3.1, 3.4 D11 and 8.6): a Writer App installation token narrowed to the
/// one repository and <c>contents: read</c>, handed to git only through <c>GIT_CONFIG_*</c> variables, with GitHub's
/// refusals mapped to non-retryable error types.
/// </summary>
public sealed class GitHubRepoRemoteTests : IDisposable
{
    private static readonly RepoId Repo = new("ssi", "sample-service");

    // Generated per run; never a stored key.
    private readonly RSA _rsa = RSA.Create(2048);
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 28, 9, 0, 0, TimeSpan.Zero));
    private readonly GitHubTokenStub _github;
    private readonly GitHubRepoRemote _remote;

    public GitHubRepoRemoteTests()
    {
        _github = new GitHubTokenStub(_time);
        var app = new GitHubAppOptions
        {
            ClientId = "Iv1.test-writer",
            BaseAddress = new Uri("https://autodev-github-proxy.test/"),
            PrivateKeyPem = _rsa.ExportPkcs8PrivateKeyPem(),
            Installations = { ["ssi"] = 7 },
        };
        IOptions<SandboxOptions> options = Options.Create(new SandboxOptions { GitHubProxy = new Uri("http://autodev-egress-proxy.test:3128"), GitHubApp = app });
        InstallationTokenProvider tokens = GitHubAppServices.CreateTokenProvider(app, production: false, () => _github, _time);
        _remote = new GitHubRepoRemote(options, tokens);
    }

    public void Dispose() => _rsa.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ReadTokenIsNarrowedToTheRepositoryAndContentsRead()
    {
        string token = await _remote.GetReadTokenAsync(Repo, Ct);

        Assert.Equal("fake-read-token-1", token);
        var request = Assert.Single(_github.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("/app/installations/7/access_tokens", request.Path);
        Assert.Equal("Bearer", request.AuthScheme);
        using JsonDocument body = JsonDocument.Parse(request.Body);
        Assert.Equal("""["sample-service"]""", body.RootElement.GetProperty("repositories").GetRawText());
        Assert.Equal("""{"contents":"read"}""", body.RootElement.GetProperty("permissions").GetRawText());

        // Cached until 10 minutes before expiry, then minted again.
        Assert.Equal(token, await _remote.GetReadTokenAsync(Repo, Ct));
        _time.Advance(TimeSpan.FromMinutes(51));
        Assert.Equal("fake-read-token-2", await _remote.GetReadTokenAsync(Repo, Ct));
    }

    [Fact]
    public async Task GitGetsTheTokenOnlyThroughConfigEnvironment()
    {
        RepoRemoteAccess access = await _remote.GetAsync(Repo, Ct);

        Assert.Equal("https://github.com/ssi/sample-service.git", access.Url);
        Assert.DoesNotContain("fake-read-token", access.Url, StringComparison.Ordinal);
        string basic = Convert.ToBase64String(Encoding.UTF8.GetBytes("x-access-token:fake-read-token-1"));
        Assert.Equal(new Dictionary<string, string>
        {
            ["GIT_ALLOW_PROTOCOL"] = "https",
            ["GIT_CONFIG_COUNT"] = "2",
            ["GIT_CONFIG_KEY_0"] = "http.extraHeader",
            ["GIT_CONFIG_VALUE_0"] = $"Authorization: Basic {basic}",
            ["GIT_CONFIG_KEY_1"] = "http.proxy",
            ["GIT_CONFIG_VALUE_1"] = "http://autodev-egress-proxy.test:3128/",
        }, access.Environment);
    }

    [Fact]
    public async Task AnOwnerWithoutAnInstallationIsNotFoundWithoutCallingGitHub()
    {
        var error = await Assert.ThrowsAsync<ApplicationFailureException>(() => _remote.GetReadTokenAsync(new RepoId("someone-else", "repo"), Ct));

        Assert.Equal(ErrorTypes.GitHubNotFound, error.ErrorType);
        Assert.True(error.NonRetryable);
        Assert.Empty(_github.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, """{"message":"Bad credentials"}""", ErrorTypes.GitHubAuth)]
    [InlineData(HttpStatusCode.Forbidden, """{"message":"Resource not accessible by integration"}""", ErrorTypes.GitHubAuth)]
    [InlineData(HttpStatusCode.NotFound, """{"message":"Not Found"}""", ErrorTypes.GitHubNotFound)]
    [InlineData(HttpStatusCode.UnprocessableEntity, """{"message":"There is at least one repository that does not exist or is not accessible to the parent installation."}""", ErrorTypes.GitHubNotFound)]
    public async Task RefusalsAreNonRetryable(HttpStatusCode status, string body, string errorType)
    {
        _github.Failure = (status, body);

        var error = await Assert.ThrowsAsync<ApplicationFailureException>(() => _remote.GetReadTokenAsync(Repo, Ct));

        Assert.Equal(errorType, error.ErrorType);
        Assert.True(error.NonRetryable);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, """{"message":"API rate limit exceeded for installation ID 7."}""")]
    [InlineData(HttpStatusCode.Forbidden, """{"message":"You have exceeded a secondary rate limit."}""")]
    [InlineData(HttpStatusCode.BadGateway, """{"message":"Server Error"}""")]
    public async Task RateLimitsAndOutagesStayRetryable(HttpStatusCode status, string body)
    {
        _github.Failure = (status, body);

        Exception error = await Assert.ThrowsAnyAsync<Exception>(() => _remote.GetReadTokenAsync(Repo, Ct));

        Assert.IsNotType<ApplicationFailureException>(error);
    }
}
