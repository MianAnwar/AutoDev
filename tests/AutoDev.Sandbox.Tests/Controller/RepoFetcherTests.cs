using System.Text.Json;
using AutoDev.Contracts;
using AutoDev.Sandbox.Controller;
using AutoDev.Sandbox.Controller.Repos;
using AutoDev.Sandbox.Tests.Support;
using Microsoft.Extensions.Options;
using Temporalio.Exceptions;

namespace AutoDev.Sandbox.Tests.Controller;

/// <summary><c>repo-fetcher</c> on a real local repository: pin, bundle cache, bare clone and repo map (spec Sections 2.3 row 12 and 3.1).</summary>
public sealed class RepoFetcherTests : IDisposable
{
    private static readonly RepoId Repo = new("ssi", "sample-service");
    private readonly TempDirectory _temp = new();
    private readonly GitRepoFixture _origin;
    private readonly GitRepoFetcher _fetcher;
    private readonly GitProcess _git;

    public RepoFetcherTests()
    {
        _origin = GitRepoFixture.Create(Path.Join(_temp.Path, "origin"), GitRepoFixture.DefaultFiles);
        IOptions<SandboxOptions> options = Options.Create(new SandboxOptions
        {
            BundleCacheRoot = _temp.Sub("cache"),
            LocalRepos = { [Repo.FullName()] = _origin.Path },
        });
        _git = new GitProcess(options);
        _fetcher = new GitRepoFetcher(_git, new LocalRepoRemote(options), new BundleCache(options), options, TimeProvider.System);
    }

    public void Dispose() => _temp.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ResolvesTheBranchToItsSha() =>
        Assert.Equal(_origin.Sha, await _fetcher.ResolveBranchAsync(Repo, "main", Ct));

    [Fact]
    public async Task UnknownBranchAndRepoAreNotFound()
    {
        var branch = await Assert.ThrowsAsync<ApplicationFailureException>(() => _fetcher.ResolveBranchAsync(Repo, "nope", Ct));
        Assert.Equal(ErrorTypes.GitHubNotFound, branch.ErrorType);
        var repo = await Assert.ThrowsAsync<ApplicationFailureException>(() => _fetcher.ResolveBranchAsync(new RepoId("ssi", "other"), "main", Ct));
        Assert.Equal(ErrorTypes.GitHubNotFound, repo.ErrorType);
        var option = await Assert.ThrowsAsync<ApplicationFailureException>(() => _fetcher.ResolveBranchAsync(Repo, "--upload-pack=x", Ct));
        Assert.Equal(ErrorTypes.BadRequest, option.ErrorType);
    }

    [Fact]
    public async Task BundleIsBuiltOnceAndClonesAtTheSha()
    {
        RepoBundle bundle = await _fetcher.GetBundleAsync(Repo, _origin.Sha, Ct);
        Assert.Equal($"{_origin.Sha}.bundle", bundle.BundleRef);
        Assert.Equal(bundle, await _fetcher.GetBundleAsync(Repo, _origin.Sha, Ct));

        string clone = Path.Join(_temp.Path, "clone");
        Cli.Git(_temp.Path, "clone", "--quiet", "--no-checkout", bundle.Path, clone);
        Cli.Git(clone, "checkout", "--quiet", "--detach", _origin.Sha);
        Assert.Equal(GitRepoFixture.DefaultFiles["README.md"], File.ReadAllText(Path.Join(clone, "README.md")));
    }

    [Fact]
    public async Task RepoMapDescribesTreeLanguagesAndTests()
    {
        string bare = await _fetcher.GetBareRepoAsync(Repo, _origin.Sha, Ct);
        string tree = await _git.RunCheckedAsync(bare, ["ls-tree", "-r", "-l", "-z", _origin.Sha], Ct);
        byte[] map = RepoMapBuilder.Build(Repo, _origin.Sha, RepoMapBuilder.ParseLsTree(tree));
        Assert.Equal(map, RepoMapBuilder.Build(Repo, _origin.Sha, RepoMapBuilder.ParseLsTree(tree)));

        using JsonDocument document = JsonDocument.Parse(map);
        JsonElement root = document.RootElement;
        Assert.Equal(GitRepoFixture.DefaultFiles.Count, root.GetProperty("files").GetInt32());
        Assert.Contains(root.GetProperty("languages").EnumerateArray(), l => l.GetProperty("language").GetString() == "C#");
        Assert.Equal(["tests/App.Tests/App.Tests.csproj"], root.GetProperty("testLayout").GetProperty("testProjects").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(["tests"], root.GetProperty("testLayout").GetProperty("testRoots").EnumerateArray().Select(e => e.GetString()));
        Assert.Contains("Directory.Build.props", root.GetProperty("buildFiles").EnumerateArray().Select(e => e.GetString()));
        Assert.False(root.GetProperty("treeTruncated").GetBoolean());
    }
}
