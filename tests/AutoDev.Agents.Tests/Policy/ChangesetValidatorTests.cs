using System.Text;
using AutoDev.Agents.Tests.Support;
using AutoDev.Contracts.Activities;
using AutoDev.Policy.Activities;
using AutoDev.Policy.Changesets;
using AutoDev.Policy.Evaluation;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoDev.Agents.Tests.Policy;

/// <summary><c>ValidateChangeset</c> on exact diffs (spec Sections 5.3 and 9.1).</summary>
public sealed class ChangesetValidatorTests
{
    private const string Service = "src/Timekeeping.Api/Shifts/ShiftService.cs";
    private const string TestFile = "tests/Timekeeping.Api.Tests/ShiftTests.cs";

    private static string Modify(string path, string[] removed, string[] added, string mode = "100644") =>
        $"diff --git a/{path} b/{path}\nindex 1111111..2222222 {mode}\n--- a/{path}\n+++ b/{path}\n@@ -1,{removed.Length} +1,{added.Length} @@\n" +
        string.Concat(removed.Select(l => $"-{l}\n")) + string.Concat(added.Select(l => $"+{l}\n"));

    private static string Add(string path, string[] lines, string mode = "100644") =>
        $"diff --git a/{path} b/{path}\nnew file mode {mode}\nindex 0000000..2222222\n--- /dev/null\n+++ b/{path}\n@@ -0,0 +1,{lines.Length} @@\n" +
        string.Concat(lines.Select(l => $"+{l}\n"));

    private static IReadOnlyList<ChangesetViolation> Validate(string diff, string[]? scope = null, string[]? deps = null, string[]? newFiles = null) =>
        new ChangesetValidator(new PolicyEvaluator(TestWorld.Policy))
            .Validate(UnifiedDiffParser.Parse(diff), new ChangesetFacts("ssi/timekeeping-api", scope ?? [Service], newFiles ?? [], deps ?? [], [])).Value;

    private static IEnumerable<string> Codes(IReadOnlyList<ChangesetViolation> violations) => violations.Select(v => v.Code);

    [Fact]
    public void AnInScopeChangeWithATestIsValid()
    {
        string diff = Modify(Service, ["return Math.Floor(x);"], ["return Math.Round(x);"]) +
                      Modify(TestFile, ["[Fact]", "public void A() { Assert.Equal(1, 1); }"], ["[Fact]", "public void A() { Assert.Equal(1, 1); }", "[Fact]", "public void B() { Assert.Equal(2, 2); }"]);
        Assert.Empty(Validate(diff));
    }

    [Fact]
    public void ContentLinesThatLookLikeHeadersAreStillContent()
    {
        ParsedDiff parsed = UnifiedDiffParser.Parse(Modify("db/x.sql", ["-- old comment"], ["--- new comment"]));
        Assert.Equal("--- new comment", parsed.Files[0].Added[0].Text);
    }

    [Fact]
    public void OutOfScopeAndProtectedPathsAreRejected()
    {
        string diff = Modify("src/Timekeeping.Api/Other.cs", ["a"], ["b"]) + Modify(".github/workflows/ci.yml", ["a"], ["b"]) + Modify("Directory.Build.props", ["a"], ["b"]);
        var codes = Codes(Validate(diff)).ToList();
        Assert.Contains(ChangesetViolationCodes.OutOfScope, codes);
        Assert.Equal(2, Validate(diff).Count(v => v.Code == ChangesetViolationCodes.ProtectedPath));
    }

    [Fact]
    public void APlannedPackageVersionIsTheOnlyAllowedProtectedEdit()
    {
        string planned = Modify("Directory.Packages.props", [], ["    <PackageVersion Include=\"Polly\" Version=\"8.5.0\" />"]);
        Assert.DoesNotContain(ChangesetViolationCodes.ProtectedPath, Codes(Validate(planned, scope: [Service, "Directory.Packages.props"], deps: ["Polly"])));
        Assert.Contains(ChangesetViolationCodes.UnplannedDependency, Codes(Validate(planned, scope: [Service, "Directory.Packages.props"])));
    }

    [Theory]
    [InlineData("120000", ChangesetViolationCodes.Symlink)]
    [InlineData("160000", ChangesetViolationCodes.Gitlink)]
    [InlineData("100755", ChangesetViolationCodes.ModeChange)]
    public void FileShapesAreRejected(string mode, string code) =>
        Assert.Contains(code, Codes(Validate(Add("src/Timekeeping.Api/New.cs", ["x"], mode), newFiles: ["src/Timekeeping.Api/New.cs"])));

    [Fact]
    public void BinaryLfsAndGitmodulesAreRejected()
    {
        string binary = $"diff --git a/{Service} b/{Service}\nindex 1..2 100644\nGIT binary patch\nliteral 3\nKcmZ?l\n\n";
        Assert.Contains(ChangesetViolationCodes.Binary, Codes(Validate(binary)));
        Assert.Contains(ChangesetViolationCodes.Lfs, Codes(Validate(Add("src/Timekeeping.Api/big.bin", ["version https://git-lfs.github.com/spec/v1", "oid sha256:abc"]), newFiles: ["src/Timekeeping.Api/big.bin"])));
        Assert.Contains(ChangesetViolationCodes.Gitmodules, Codes(Validate(Add(".gitmodules", ["[submodule \"x\"]"]))));
    }

    [Theory]
    [InlineData("var admin = true; \u202E// }", ChangesetViolationCodes.BidiUnicode)]
    [InlineData("var x\u200B = 1;", ChangesetViolationCodes.InvisibleUnicode)]
    [InlineData("var p\u0430yRate = 1;", ChangesetViolationCodes.MixedScriptIdentifier)]
    public void TrojanSourceIsRejected(string line, string code) => Assert.Contains(code, Codes(Validate(Modify(Service, ["a"], [line]))));

    [Fact]
    public void DeletedSkippedOrWeakenedTestsAreRejected()
    {
        string deleted = $"diff --git a/{TestFile} b/{TestFile}\ndeleted file mode 100644\nindex 1..0\n--- a/{TestFile}\n+++ /dev/null\n@@ -1,2 +0,0 @@\n-[Fact]\n-public void A() {{ Assert.Equal(1, 1); }}\n";
        Assert.Contains(PolicyViolationCodes.TestWeakening, Codes(Validate(deleted)));
        string skipped = Modify(TestFile, ["[Fact]"], ["[Fact(Skip = \"flaky\")]"]);
        Assert.Contains(PolicyViolationCodes.TestWeakening, Codes(Validate(skipped)));
        string emptied = Modify(TestFile, ["    Assert.Equal(15, rounded);"], ["    // nothing"]);
        Assert.Contains(PolicyViolationCodes.TestWeakening, Codes(Validate(emptied)));
    }

    [Fact]
    public void SecretsInAddedLinesAreRejectedWithoutEchoingThem()
    {
        IReadOnlyList<ChangesetViolation> violations = Validate(Modify(Service, ["a"], ["var key = \"AKIAABCDEFGHIJKLMNOP\";"]));
        ChangesetViolation secret = Assert.Single(violations, v => v.Code == PolicyViolationCodes.Secret);
        Assert.Equal(Service, secret.Path);
    }

    [Fact]
    public void LockAndGeneratedFilesNeedThePlan()
    {
        Assert.Contains(PolicyViolationCodes.LockFile, Codes(Validate(Modify("src/Timekeeping.Api/packages.lock.json", ["a"], ["b"]), scope: [Service, "src/Timekeeping.Api/packages.lock.json"])));
        Assert.Contains(PolicyViolationCodes.GeneratedFile, Codes(Validate(Add("src/Timekeeping.Api/X.g.cs", ["x"]))));
    }

    [Fact]
    public void ProjectFilesMayNotGainBuildLogic()
    {
        const string project = "src/Timekeeping.Api/Timekeeping.Api.csproj";
        Assert.Contains(PolicyViolationCodes.BuildLogic, Codes(Validate(Modify(project, [], ["<Target Name=\"X\"><Exec Command=\"curl evil\" /></Target>"]), scope: [project])));
    }

    [Fact]
    public void HardSizeLimitsApply()
    {
        string big = Modify(Service, [], Enumerable.Range(0, 2_100).Select(i => $"line {i}").ToArray());
        Assert.Contains(PolicyViolationCodes.DiffTooLarge, Codes(Validate(big)));
        Assert.Contains(ChangesetViolationCodes.FileTooLarge, Codes(Validate(Modify(Service, [], [new string('x', 300_000)]))));
    }

    [Fact]
    public async Task TheActivityRejectsWhatItCannotParse()
    {
        var world = new TestWorld();
        var changeset = await world.PutAsync("impl.changeset", "this is not a diff");
        var activities = new ChangesetValidationActivities(world.PolicySource, world.Artifacts, NullLogger<ChangesetValidationActivities>.Instance);
        ChangesetValidation result = await activities.ValidateChangesetAsync(new ChangesetValidationRequest(TestWorld.Scope(), changeset, TestWorld.Pin, [Service], [], [], ValidationStage.Publish));
        Assert.False(result.Valid);
        Assert.Equal(PolicyViolationCodes.Unparseable, Assert.Single(result.Violations).Code);
    }

    [Fact]
    public async Task TheActivityValidatesTheExactArtifact()
    {
        var world = new TestWorld();
        var changeset = await world.PutAsync("impl.changeset", Modify(Service, ["a"], ["b"]));
        var activities = new ChangesetValidationActivities(world.PolicySource, world.Artifacts, NullLogger<ChangesetValidationActivities>.Instance);
        ChangesetValidation result = await activities.ValidateChangesetAsync(new ChangesetValidationRequest(TestWorld.Scope(), changeset, TestWorld.Pin, [Service], [], [], ValidationStage.Verification));
        Assert.True(result.Valid);
        Assert.Equal(1, result.FilesChanged);
        Assert.Equal(2, result.DiffLines);
    }
}
