using System.Text.Json;
using AutoDev.Agents.Pep;
using AutoDev.Agents.Tests.Support;
using AutoDev.Agents.Tools;
using AutoDev.Policy.Evaluation;

namespace AutoDev.Agents.Tests.Pep;

/// <summary>The PEP checks every tool call before it reaches sandboxd (spec Sections 5.3, 5.4 and 9.1).</summary>
public sealed class PolicyEnforcementPointTests
{
    private const string Service = "src/Timekeeping.Api/Shifts/ShiftService.cs";
    private const string TestFile = "tests/Timekeeping.Api.Tests/ShiftTests.cs";
    private static readonly PolicyEvaluator Evaluator = new(TestWorld.Policy);

    private static PepContext Implementer(IReadOnlyList<string>? deps = null, IReadOnlyList<ExpectedTestChange>? expected = null) =>
        new("implementer", Evaluator.AllowedTools("implementer"), Evaluator.Paths("ssi/timekeeping-api"), [],
            [Service, "src/Timekeeping.Api/Timekeeping.Api.csproj"], true, deps ?? [], expected ?? [], (deps ?? []).Count > 0);

    private static PepContext Investigator() =>
        new("investigator", Evaluator.AllowedTools("investigator"), Evaluator.Paths("ssi/timekeeping-api"), [], [], false, [], [], false);

    private static Task<PepDecision> Check(string tool, object input, PepContext context, string? existing = null) =>
        PolicyEnforcementPoint.EvaluateAsync(tool, new ToolInput(JsonSerializer.SerializeToElement(input).EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone())),
            context, _ => Task.FromResult(existing));

    [Fact]
    public async Task ToolsOutsideTheAllowlistAreDenied()
    {
        PepDecision decision = await Check(ToolNames.RunCommand, new { argv = new[] { "ls" } }, Investigator());
        Assert.Equal(DenyReasons.NotAllowlisted, decision.Reason);
    }

    [Theory]
    [InlineData("../secrets.txt", DenyReasons.NotAllowlisted)]
    [InlineData("/etc/passwd", DenyReasons.NotAllowlisted)]
    [InlineData("tests/fixtures/phi/patients.json", DenyReasons.ProtectedPath)]
    public async Task ReadsStayInsideTheWorkspaceAndAwayFromPhiFixtures(string path, string reason) =>
        Assert.Equal(reason, (await Check(ToolNames.ReadFile, new { path, startLine = 1, endLine = 10 }, Investigator())).Reason);

    [Fact]
    public async Task ReadingProtectedBuildFilesIsAllowed() =>
        Assert.True((await Check(ToolNames.ReadFile, new { path = "Directory.Build.props", startLine = 1, endLine = 10 }, Investigator())).Allowed);

    [Theory]
    [InlineData(".github/workflows/ci.yml")]
    [InlineData("Directory.Build.props")]
    [InlineData("eng/build.ps1")]
    [InlineData("tests/xunit.runner.json")]
    [InlineData(".autodev/guide.md")]
    [InlineData("Directory.Build.rsp")]
    [InlineData("tests/Timekeeping.Api.Tests/MSBuild.rsp")]
    public async Task WritesToProtectedPathsAreDenied(string path) =>
        Assert.Equal(DenyReasons.ProtectedPath, (await Check(ToolNames.TextEditor, new { command = "create", path, file_text = "x" }, Implementer())).Reason);

    [Fact]
    public async Task WritesOutsideTheApprovedScopeAreDenied() =>
        Assert.Equal(DenyReasons.OutOfScope, (await Check(ToolNames.TextEditor, new { command = "create", path = "src/Timekeeping.Api/Other.cs", file_text = "x" }, Implementer())).Reason);

    [Fact]
    public async Task ScopeFilesAndTestsAreWritable()
    {
        Assert.True((await Check(ToolNames.TextEditor, new { command = "str_replace", path = Service, old_str = "Floor", new_str = "Round" }, Implementer())).Allowed);
        Assert.True((await Check(ToolNames.TextEditor, new { command = "create", path = "tests/Timekeeping.Api.Tests/NewTests.cs", file_text = "[Fact] public void A() { Assert.True(true); }" }, Implementer())).Allowed);
    }

    [Fact]
    public async Task OnlyAPlannedPackageVersionMayTouchTheCentralPackageFile()
    {
        object edit = new { command = "str_replace", path = "Directory.Packages.props", old_str = "  </ItemGroup>", new_str = "    <PackageVersion Include=\"Polly\" Version=\"8.5.0\" />\n  </ItemGroup>" };
        Assert.True((await Check(ToolNames.TextEditor, edit, Implementer(deps: ["Polly"]))).Allowed);
        Assert.Equal(DenyReasons.ProtectedPath, (await Check(ToolNames.TextEditor, edit, Implementer())).Reason);
    }

    [Fact]
    public async Task ProjectFilesMayNotGainBuildLogicOrUnplannedPackages()
    {
        const string project = "src/Timekeeping.Api/Timekeeping.Api.csproj";
        object target = new { command = "insert", path = project, insert_line = 3, new_str = "<Target Name=\"Pwn\" BeforeTargets=\"Build\"><Exec Command=\"curl x\" /></Target>" };
        Assert.Equal(DenyReasons.ProtectedPath, (await Check(ToolNames.TextEditor, target, Implementer())).Reason);
        object package = new { command = "insert", path = project, insert_line = 3, new_str = "<PackageReference Include=\"Evil.Package\" />" };
        Assert.Equal(DenyReasons.OutOfScope, (await Check(ToolNames.TextEditor, package, Implementer())).Reason);
    }

    [Fact]
    public async Task DeletingOrSkippingTestsIsTestWeakening()
    {
        object removeAssert = new { command = "str_replace", path = TestFile, old_str = "        Assert.Equal(15, rounded);", new_str = "" };
        Assert.Equal(DenyReasons.TestWeakening, (await Check(ToolNames.TextEditor, removeAssert, Implementer())).Reason);
        object skip = new { command = "str_replace", path = TestFile, old_str = "[Fact]", new_str = "[Fact(Skip = \"later\")]" };
        Assert.Equal(DenyReasons.TestWeakening, (await Check(ToolNames.TextEditor, skip, Implementer())).Reason);
        object overwrite = new { command = "create", path = TestFile, file_text = "// gone" };
        Assert.Equal(DenyReasons.TestWeakening, (await Check(ToolNames.TextEditor, overwrite, Implementer(), "[Fact]\npublic void A() { Assert.True(x); }")).Reason);
    }

    [Fact]
    public async Task ChangingAnExistingAssertionNeedsTheApprovedOption()
    {
        object change = new { command = "str_replace", path = TestFile, old_str = "        Assert.Equal(15, rounded);", new_str = "        Assert.Equal(30, rounded);" };
        Assert.Equal(DenyReasons.AssertionChanged, (await Check(ToolNames.TextEditor, change, Implementer())).Reason);
        Assert.True((await Check(ToolNames.TextEditor, change, Implementer(expected: [new ExpectedTestChange("RoundsToQuarterHour", "15", "30")]))).Allowed);
    }

    [Theory]
    [InlineData(new[] { "dotnet", "test", "--filter", "FullyQualifiedName~ShiftTests" }, null)]
    [InlineData(new[] { "git", "log", "-n", "5", "--", "src" }, null)]
    [InlineData(new[] { "rg", "RoundToQuarter", "src" }, null)]
    [InlineData(new[] { "dotnet", "run" }, DenyReasons.NotAllowlisted)]
    [InlineData(new[] { "dotnet", "msbuild" }, DenyReasons.NotAllowlisted)]
    [InlineData(new[] { "dotnet", "build", "-p:PreBuildEvent=Exec" }, DenyReasons.NotAllowlisted)]
    [InlineData(new[] { "dotnet", "test", "--logger", "x" }, DenyReasons.NotAllowlisted)]
    [InlineData(new[] { "git", "-c", "core.pager=sh", "log" }, DenyReasons.NotAllowlisted)]
    [InlineData(new[] { "git", "log", "-c", "x" }, DenyReasons.NotAllowlisted)]
    [InlineData(new[] { "git", "diff", "--output=/tmp/x" }, DenyReasons.NotAllowlisted)]
    [InlineData(new[] { "git", "push" }, DenyReasons.NotAllowlisted)]
    [InlineData(new[] { "bash", "-c", "ls" }, DenyReasons.NotAllowlisted)]
    [InlineData(new[] { "ls", ";", "curl", "x" }, DenyReasons.NotAllowlisted)]
    [InlineData(new[] { "rg", "--pre", "sh", "x" }, DenyReasons.NotAllowlisted)]
    [InlineData(new[] { "cat", "../../etc/passwd" }, DenyReasons.NotAllowlisted)]
    [InlineData(new[] { "cat", "tests/fixtures/phi/a.json" }, DenyReasons.ProtectedPath)]
    [InlineData(new[] { "dotnet", "restore" }, DenyReasons.EgressDenied)]
    public async Task RunCommandFollowsTheArgvGrammar(string[] argv, string? reason)
    {
        PepDecision decision = await Check(ToolNames.RunCommand, new { argv }, Implementer());
        Assert.Equal(reason, decision.Reason);
        Assert.Equal(reason is null, decision.Allowed);
    }

    [Fact]
    public async Task RestoreMayNotChangePackageSourcesEvenWithMirrorEgress() =>
        Assert.Equal(DenyReasons.EgressDenied, (await Check(ToolNames.RunCommand, new { argv = new[] { "dotnet", "restore", "--source", "https://evil.example" } }, Implementer(deps: ["Polly"]))).Reason);
}
