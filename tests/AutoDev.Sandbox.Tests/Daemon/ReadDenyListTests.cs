extern alias sandboxd;

using AutoDev.Sandbox.Tests.Support;
using Grpc.Core;
using sandboxd::AutoDev.Sandbox.Daemon.Execution;
using sandboxd::AutoDev.Sandbox.Daemon.Workspace;

namespace AutoDev.Sandbox.Tests.Daemon;

/// <summary>
/// PHI-fixture deny-list semantics and the <c>run_command</c> argv rewrite (spec Sections 5.3 and 9.1; finding HYG-1):
/// policy glob dialect, case, folders, git exclude pathspecs, rg excludes and the refusals that keep them sound.
/// </summary>
public sealed class ReadDenyListTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly DaemonParts _daemon;

    public ReadDenyListTests()
    {
        _daemon = new DaemonParts(_temp);
        Directory.CreateDirectory(_daemon.At("src/App"));
        File.WriteAllText(_daemon.At("src/App/A.cs"), "class A {}\n");
        _daemon.Guard.DenyReads(PhiFixtures.PolicyDenyList);
    }

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData("tests/fixtures/phi/x.json", true)]
    [InlineData("fixtures/phi/x.json", true)]
    [InlineData("tests/fixtures/phi", true)]
    [InlineData("tests/fixtures/phi/sub/deep.json", true)]
    [InlineData("tests/FIXTURES/Phi/x.json", true)]
    [InlineData("a/TestData/Patients/p.json", true)]
    [InlineData("src/sample.phi.json", true)]
    [InlineData("sample.phi.json", true)]
    [InlineData("tests/fixtures", false)]
    [InlineData("tests/fixtures/phix/x.json", false)]
    [InlineData("src/sample.json", false)]
    [InlineData("", false)]
    public void PolicyPatternsDenyFilesFoldersAndContents(string path, bool denied) =>
        Assert.Equal(denied, ReadDenyList.Create(PhiFixtures.PolicyDenyList).Denies(path));

    [Fact]
    public void AnchorsTrailingSlashesAndFoldersFollowThePolicyDialect()
    {
        ReadDenyList list = ReadDenyList.Create(["/secrets", "data/patients/", "*.mrn"]);
        Assert.True(list.Denies("secrets/a.txt"));
        Assert.False(list.Denies("src/secrets/a.txt"));
        Assert.True(list.Denies("data/patients/a.json"));
        Assert.True(list.Denies("deep/x.mrn"));
        Assert.True(list.Denies("deep/x.mrn/inside.txt"));
        Assert.True(ReadDenyList.Empty.IsEmpty);
        Assert.False(ReadDenyList.Empty.Denies("tests/fixtures/phi/x.json"));
    }

    [Theory]
    [InlineData("**/fixtures/phi/**", true)]
    [InlineData("/build.*", true)]
    [InlineData("", false)]
    [InlineData("/", false)]
    [InlineData("  ", false)]
    [InlineData("../outside/**", false)]
    [InlineData("a\\b", false)]
    [InlineData("a\nb", false)]
    public void PatternValidation(string pattern, bool valid) => Assert.Equal(valid, ReadDenyList.IsValidPattern(pattern));

    [Fact]
    public void ARebindCanOnlyAddPatterns()
    {
        ReadDenyList list = ReadDenyList.Create(["**/a/**"]).With(["**/b/**"]).With([]);
        Assert.Equal(["**/a/**", "**/b/**"], list.Patterns);
        Assert.Equal([":(top,exclude,glob,icase)**/a/**", ":(top,exclude,glob,icase)**/b/**"], list.GitExcludes());
        Assert.Equal([":(top,exclude,glob,icase)**/*.mrn", ":(top,exclude,glob,icase)**/*.mrn/**"], ReadDenyList.Create(["*.mrn"]).GitExcludes());
    }

    [Fact]
    public void GitTreeReadersGetRootAnchoredExcludes()
    {
        string[] excludes = [.. _daemon.Guard.DeniedReads.GitExcludes()];
        Assert.Equal(["git", "show", "HEAD", "--", .. excludes], Apply("git", "show", "HEAD"));
        Assert.Equal(["git", "log", "-p", "--", "src", .. excludes], Apply("git", "log", "-p", "--", "src"));
        // -L limits git to one file (checked as an argument), and git refuses pathspecs with it; status and blame list names or one path.
        Assert.Equal(["git", "log", "-L1,2:src/App/A.cs"], Apply("git", "log", "-L1,2:src/App/A.cs"));
        Assert.Equal(["git", "status"], Apply("git", "status"));
    }

    [Fact]
    public void GitRefusesFollowAndPathsBeforeTheSeparator()
    {
        Assert.Equal(StatusCode.PermissionDenied, Assert.Throws<RpcException>(() => Apply("git", "log", "--follow", "--", "src/App/A.cs")).StatusCode);
        Assert.Equal(StatusCode.InvalidArgument, Assert.Throws<RpcException>(() => Apply("git", "diff", "src/App/A.cs")).StatusCode);
    }

    [Fact]
    public void RgGetsExcludesBeforeTheSeparatorAndMayNotFollowSymlinks()
    {
        string[] excludes = ["--iglob=!**/fixtures/phi/**", "--iglob=!**/TestData/Patients/**", "--iglob=!**/*.phi.json"];
        Assert.Equal(["rg", "-n", "Calculator", "src", .. excludes], Apply("rg", "-n", "Calculator", "src"));
        Assert.Equal(["rg", .. excludes, "--", "-pattern"], Apply("rg", "--", "-pattern"));
        Assert.Equal(StatusCode.PermissionDenied, Assert.Throws<RpcException>(() => Apply("rg", "--follow", "x")).StatusCode);
        Assert.Equal(StatusCode.PermissionDenied, Assert.Throws<RpcException>(() => Apply("rg", "-niL", "x")).StatusCode);
        // rg matches globs from its working directory, so the excludes hold only from the root.
        Assert.Equal(StatusCode.InvalidArgument, Assert.Throws<RpcException>(() =>
            CommandReadGuard.Apply(["rg", "x"], _daemon.Guard.ResolveForRead("src"), _daemon.Guard)).StatusCode);
    }

    [Fact]
    public async Task ArgumentsAndOptionValuesNamingDeniedPathsAreRefused()
    {
        foreach (string[] argv in new[]
        {
            new[] { "cat", "tests/fixtures/phi/x.json" },
            new[] { "rg", "--file=tests/fixtures/phi/x.json", "src" },
            new[] { "rg", "-ftests/fixtures/phi/x.json", "src" },
            new[] { "wc", "-l", "./src/sample.phi.json" },
            new[] { "git", "show", ":0:tests/fixtures/phi/x.json" },
        })
            await PhiFixtures.AssertDenied(Task.Run(() => Apply(argv), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void DotnetAndAnEmptyListAreLeftAlone()
    {
        Assert.Equal(["dotnet", "test", "--filter", "tests/fixtures/phi"], Apply("dotnet", "test", "--filter", "tests/fixtures/phi"));
        var open = new DaemonParts(_temp, "open");
        Assert.Equal(["git", "show", "HEAD:tests/fixtures/phi/x.json"],
            CommandReadGuard.Apply(["git", "show", "HEAD:tests/fixtures/phi/x.json"], open.Guard.ResolveForRead(""), open.Guard));
    }

    private IReadOnlyList<string> Apply(params string[] argv) => CommandReadGuard.Apply(argv, _daemon.Guard.ResolveForRead(""), _daemon.Guard);
}
