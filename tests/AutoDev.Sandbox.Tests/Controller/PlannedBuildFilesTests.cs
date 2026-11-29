using System.Text;
using AutoDev.Sandbox.Controller.Verification;

namespace AutoDev.Sandbox.Tests.Controller;

/// <summary>
/// The planned <c>PackageVersion</c> exception to restoring build infrastructure in verification (spec Sections 5.3 and 9.1):
/// only added entries for the option's new dependencies, in the root <c>Directory.Packages.props</c>.
/// </summary>
public sealed class PlannedBuildFilesTests
{
    private static readonly IReadOnlySet<string> Polly = PlannedBuildFiles.NewDependencies(Encoding.UTF8.GetBytes("""{"newDependencies":["Polly"]}"""));

    private const string Source = """
        diff --git a/src/App/Calculator.cs b/src/App/Calculator.cs
        index 1111111..2222222 100644
        --- a/src/App/Calculator.cs
        +++ b/src/App/Calculator.cs
        @@ -1 +1 @@
        -// old
        +// new
        """;

    [Fact]
    public void AddedEntriesForListedPackagesArePlanned() =>
        Assert.Equal(["Directory.Packages.props"], PlannedBuildFiles.Find(Source + "\n" + Props("+    <PackageVersion Include=\"polly\" Version=\"8.5.2\" />\n+") + "\n" + Source, Polly));

    [Theory]
    [InlineData("+    <PackageVersion Include=\"Newtonsoft.Json\" Version=\"13.0.3\" />")]
    [InlineData("+    <PackageVersion Include=\"Polly\" Version=\"8.5.2\" Condition=\"true\" />")]
    [InlineData("+    <PackageVersion Include=\"Polly\" Version=\"$(PollyVersion)\" />")]
    [InlineData("+    <PackageVersion Include=\"Polly\" Version=\"8.5.2\" /><Import Project=\"evil.props\" />")]
    [InlineData("+    <PackageVersion Include=\"Polly\" Version=\"8.5.2\" />\n-    <PackageVersion Include=\"Serilog\" Version=\"4.0.0\" />")]
    [InlineData("+  <Target Name=\"X\" />")]
    [InlineData("+")]
    public void AnyOtherChangeLeavesTheFileProtected(string hunk) => Assert.Empty(PlannedBuildFiles.Find(Props(hunk), Polly));

    [Fact]
    public void OnlyAModifiedRootFileIsEligible()
    {
        string entry = "+    <PackageVersion Include=\"Polly\" Version=\"8.5.2\" />";
        Assert.Empty(PlannedBuildFiles.Find(Props(entry).Replace("Directory.Packages.props", "src/Directory.Packages.props", StringComparison.Ordinal), Polly));
        Assert.Empty(PlannedBuildFiles.Find(Props(entry).Replace("--- a/Directory.Packages.props", "--- /dev/null", StringComparison.Ordinal), Polly));
        Assert.Empty(PlannedBuildFiles.Find(Props(entry).Replace("index 3333333..4444444 100644", "old mode 100644\nnew mode 100755\nindex 3333333..4444444", StringComparison.Ordinal), Polly));
        Assert.Empty(PlannedBuildFiles.Find(Props(entry), PlannedBuildFiles.NewDependencies(null)));
        Assert.Empty(PlannedBuildFiles.Find(Source, Polly));
    }

    [Fact]
    public void NewDependenciesAreValidPackageIds() =>
        Assert.Equal(["Polly"], PlannedBuildFiles.NewDependencies(Encoding.UTF8.GetBytes("""{"newDependencies":["Polly","../x","",7,null,"a b"]}""")));

    private static string Props(string hunk) => $"""
        diff --git a/Directory.Packages.props b/Directory.Packages.props
        index 3333333..4444444 100644
        --- a/Directory.Packages.props
        +++ b/Directory.Packages.props
        @@ -3,2 +3,3 @@
             <PackageVersion Include="Serilog" Version="4.0.0" />
        {hunk}
           </ItemGroup>
        """;
}
