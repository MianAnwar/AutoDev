using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;

namespace AutoDev.GitHubApps.Tests;

/// <summary>
/// Installation tokens narrowed by repository and permissions (spec Section 8.6), including the <c>contents: read</c>
/// clone token of <c>repo-fetcher</c> (Section 3.1).
/// </summary>
public sealed class InstallationTokenProviderTests : IDisposable
{
    private const string Owner = "ssi";
    private const string Repo = "timekeeping-api";

    // Generated per run; never a stored key.
    private readonly RSA _rsa = RSA.Create(2048);
    private readonly PemGitHubAppJwtSigner _signer;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 3, 15, 0, 0, TimeSpan.Zero));
    private readonly TokenEndpointHandler _github;
    private readonly InstallationTokenProvider _tokens;

    public InstallationTokenProviderTests()
    {
        _signer = new PemGitHubAppJwtSigner(_rsa.ExportPkcs8PrivateKeyPem());
        _github = new TokenEndpointHandler(_time);
        var app = new GitHubAppOptions
        {
            ClientId = "Iv1.test-reader",
            BaseAddress = new Uri("https://autodev-github-proxy.test/"),
            Installations = { [Owner] = 41 },
        };
        _tokens = new InstallationTokenProvider(app, _signer, () => _github, _time);
    }

    [Fact]
    public async Task ContentsReadTokenIsNarrowedToTheRepositoryAndThePermission()
    {
        string token = await _tokens.GetTokenAsync(Owner, Repo, GitHubTokenPermissions.ContentsRead, TestContext.Current.CancellationToken);

        Assert.Equal("fake-installation-token-1", token);
        var request = Assert.Single(_github.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("/app/installations/41/access_tokens", request.Path);
        Assert.Equal("Bearer", request.AuthScheme);
        using JsonDocument body = JsonDocument.Parse(request.Body);
        Assert.Equal($"""["{Repo}"]""", body.RootElement.GetProperty("repositories").GetRawText());
        Assert.Equal("""{"contents":"read"}""", body.RootElement.GetProperty("permissions").GetRawText());
    }

    [Fact]
    public async Task UnnarrowedTokenAsksForNoPermissions()
    {
        await _tokens.GetTokenAsync(Owner, Repo, TestContext.Current.CancellationToken);

        using JsonDocument body = JsonDocument.Parse(Assert.Single(_github.Requests).Body);
        Assert.False(body.RootElement.TryGetProperty("permissions", out _));
        Assert.False(GitHubTokenPermissions.Installation.IsNarrowed);
    }

    [Fact]
    public async Task EachPermissionSetIsCachedSeparately()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string narrowed = await _tokens.GetTokenAsync(Owner, Repo, GitHubTokenPermissions.ContentsRead, ct);
        Assert.Equal(narrowed, await _tokens.GetTokenAsync(Owner, Repo, GitHubTokenPermissions.Of(("contents", "read")), ct));

        // A narrowed token is never served for a wider request, nor the other way round.
        string full = await _tokens.GetTokenAsync(Owner, Repo, ct);
        string pulls = await _tokens.GetTokenAsync(Owner, Repo, GitHubTokenPermissions.Of(("pull_requests", "write"), ("contents", "read")), ct);

        Assert.Equal(3, new[] { narrowed, full, pulls }.Distinct().Count());
        Assert.Equal(3, _github.Requests.Count);
    }

    [Fact]
    public async Task NarrowedTokenIsRefreshedTenMinutesBeforeExpiry()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string first = await _tokens.GetTokenAsync(Owner, Repo, GitHubTokenPermissions.ContentsRead, ct);

        _time.Advance(TimeSpan.FromMinutes(49));
        Assert.Equal(first, await _tokens.GetTokenAsync(Owner, Repo, GitHubTokenPermissions.ContentsRead, ct));

        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.NotEqual(first, await _tokens.GetTokenAsync(Owner, Repo, GitHubTokenPermissions.ContentsRead, ct));
        Assert.Equal(2, _github.Requests.Count);
    }

    [Theory]
    [InlineData("contents", "admin")]
    [InlineData("Contents", "read")]
    [InlineData("contents read", "read")]
    [InlineData("", "read")]
    public void PermissionsRefuseAdminAccessAndMalformedNames(string permission, string access) =>
        Assert.Throws<ArgumentException>(() => GitHubTokenPermissions.Of((permission, access)));

    [Fact]
    public void PermissionsRefuseAPermissionListedTwice() =>
        Assert.Throws<ArgumentException>(() => GitHubTokenPermissions.Of(("contents", "read"), ("contents", "write")));

    public void Dispose()
    {
        _signer.Dispose();
        _rsa.Dispose();
        _github.Dispose();
    }
}
