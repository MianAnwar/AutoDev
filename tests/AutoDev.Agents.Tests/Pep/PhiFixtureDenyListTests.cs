using System.Text.Json;
using AutoDev.Agents.Pep;
using AutoDev.Agents.Tests.Support;
using AutoDev.Agents.Tools;
using AutoDev.Policy.Evaluation;

namespace AutoDev.Agents.Tests.Pep;

/// <summary>
/// The PHI-fixture deny-list beyond path-shaped reads (spec Section 9.1, finding HYG-1): <c>search_code</c> globs,
/// git <c>&lt;rev&gt;:&lt;path&gt;</c> arguments, every <c>run_command</c> path argument, and the exclusions appended to
/// a bare <c>rg</c> and to git log, show and diff.
/// </summary>
public sealed class PhiFixtureDenyListTests
{
    private static readonly PolicyEvaluator Evaluator = new(TestWorld.Policy);

    private static PepContext Implementer() =>
        new("implementer", Evaluator.AllowedTools("implementer"), Evaluator.Paths("ssi/timekeeping-api"), [], [], true, [], [], false);

    private static PepContext Investigator() =>
        new("investigator", Evaluator.AllowedTools("investigator"), Evaluator.Paths("ssi/timekeeping-api"), [], [], false, [], [], false);

    private static Task<PepDecision> Check(string tool, object input, PepContext context) =>
        PolicyEnforcementPoint.EvaluateAsync(tool, new ToolInput(JsonSerializer.SerializeToElement(input).EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone())),
            context, _ => Task.FromResult<string?>(null));

    private static Task<PepDecision> Command(params string[] argv) => Check(ToolNames.RunCommand, new { argv }, Implementer());

    [Theory]
    [InlineData("tests/fixtures/phi/**")]
    [InlineData("tests/fixtures/phi/*.json")]
    [InlineData("**/fixtures/phi/**")]
    [InlineData("**/*.phi.json")]
    [InlineData("src/TestData/Patients/**")]
    [InlineData("tests/FIXTURES/Phi/*")]
    [InlineData("tests/fixtures/{phi,other}/*.json")]
    public async Task SearchGlobsAimedAtFixturesAreDenied(string pathGlob) =>
        Assert.Equal(DenyReasons.ProtectedPath, (await Check(ToolNames.SearchCode, new { query = "MRN", pathGlob }, Investigator())).Reason);

    [Theory]
    [InlineData("")]
    [InlineData("**")]
    [InlineData("src/**/*.cs")]
    [InlineData("tests/**")]
    public async Task BroadSearchGlobsAreAllowedAndFilteredDownstream(string pathGlob) =>
        Assert.True((await Check(ToolNames.SearchCode, new { query = "Round", pathGlob }, Investigator())).Allowed);

    [Theory]
    [InlineData("HEAD:tests/fixtures/phi/x.json")]
    [InlineData(":tests/fixtures/phi/x.json")]
    [InlineData(":0:tests/fixtures/phi/x.json")]
    [InlineData("HEAD~1:./tests/fixtures/phi/x.json")]
    [InlineData("HEAD:tests/fixtures/../fixtures/phi/x.json")]
    [InlineData("HEAD:TESTS/Fixtures/PHI/x.json")]
    [InlineData("HEAD:tests/fixtures/phi")]
    [InlineData("3f9a1c2:src/TestData/Patients/p.json")]
    [InlineData("HEAD:a.phi.json")]
    public async Task GitShowOfARevisionPathInAFixtureIsDenied(string revisionPath) =>
        Assert.Equal(DenyReasons.ProtectedPath, (await Command("git", "show", revisionPath)).Reason);

    [Theory]
    [InlineData("git", "log", "-p", "--", "tests/fixtures/phi/x.json")]
    [InlineData("git", "diff", "HEAD~1", "--", ":(icase)TESTS/FIXTURES/PHI/x.json")]
    [InlineData("git", "log", "-L1,5:tests/fixtures/phi/x.json")]
    [InlineData("git", "blame", "tests/fixtures/phi/x.json")]
    [InlineData("git", "blame", "--contents=tests/fixtures/phi/x.json", "src/A.cs")]
    public async Task GitPathArgumentsInFixturesAreDenied(params string[] argv)
    {
        PepDecision decision = await Command(argv);
        Assert.False(decision.Allowed);
    }

    [Fact]
    public async Task GitLogShowAndDiffCarryTheDenyListAsExcludePathspecs()
    {
        PepDecision show = await Command("git", "show", "HEAD");
        Assert.True(show.Allowed);
        Assert.Equal(["git", "show", "HEAD", ":(exclude,glob,icase)**/fixtures/phi/**", ":(exclude,glob,icase)**/TestData/Patients/**",
            ":(exclude,glob,icase)**/*.phi.json"], show.Argv);
        Assert.Contains(":(exclude,glob,icase)**/fixtures/phi/**", (await Command("git", "log", "-p", "--", "*.json")).Argv!);
        Assert.Contains(":(exclude,glob,icase)**/fixtures/phi/**", (await Command("git", "diff", "HEAD~3..HEAD")).Argv!);
        Assert.Null((await Command("git", "status")).Argv);
        Assert.Equal(DenyReasons.NotAllowlisted, (await Command("git", "log", "--follow", "--", "src/A.cs")).Reason);
    }

    [Fact]
    public async Task ABareRgGetsTheDenyListAsCaseInsensitiveExcludesBeforeAnyDoubleDash()
    {
        PepDecision bare = await Command("rg", "MRN");
        Assert.Equal(["rg", "MRN", "--iglob=!**/fixtures/phi/**", "--iglob=!**/TestData/Patients/**", "--iglob=!**/*.phi.json"], bare.Argv);
        PepDecision dashed = await Command("rg", "-n", "--", "-MRN", "src");
        Assert.Equal(["rg", "-n", "--iglob=!**/fixtures/phi/**", "--iglob=!**/TestData/Patients/**", "--iglob=!**/*.phi.json", "--", "-MRN", "src"], dashed.Argv);
    }

    [Theory]
    [InlineData("rg", "MRN", "tests/fixtures/phi")]
    [InlineData("rg", "MRN", "tests/fixtures/phi/x.json")]
    [InlineData("rg", "-f", "tests/fixtures/phi/x.json", "src")]
    [InlineData("rg", "--file=tests/fixtures/phi/x.json", "src")]
    [InlineData("rg", "-ftests/fixtures/phi/x.json", "src")]
    [InlineData("rg", "MRN", "--glob=tests/fixtures/phi/**")]
    [InlineData("rg", "-L", "MRN")]
    [InlineData("rg", "-inL", "MRN")]
    [InlineData("rg", "--follow", "MRN")]
    [InlineData("ls", "tests/fixtures/phi")]
    [InlineData("head", "-n", "5", "src/Fixtures/PHI/a.json")]
    [InlineData("wc", "--files0-from=tests/fixtures/phi/x.json")]
    public async Task FileToolArgumentsReachingFixturesAreDenied(params string[] argv) =>
        Assert.False((await Command(argv)).Allowed);

    [Fact]
    public async Task AnRgPatternThatLooksLikeAFlagValueIsNotMistakenForSymlinkFollowing() =>
        Assert.True((await Command("rg", "-eLog", "src")).Allowed);

    [Theory]
    [InlineData("HEAD:tests/fixtures/phi/x.json", "src/A.cs", DenyReasons.ProtectedPath)]
    [InlineData("HEAD:src/A.cs", "src/A.cs", DenyReasons.NotAllowlisted)]
    [InlineData("3f9a1c27d4e5", "tests/fixtures/phi", DenyReasons.ProtectedPath)]
    public async Task TheGitShowToolTakesACommitAndAPathSeparately(string sha, string path, string reason) =>
        Assert.Equal(reason, (await Check(ToolNames.GitShow, new { sha, path }, Investigator())).Reason);

    [Fact]
    public async Task ListingAFixtureDirectoryIsDenied() =>
        Assert.Equal(DenyReasons.ProtectedPath, (await Check(ToolNames.ListDir, new { path = "tests/fixtures/phi/" }, Investigator())).Reason);
}
