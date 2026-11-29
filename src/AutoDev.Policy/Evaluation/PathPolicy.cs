using AutoDev.Policy.Paths;
using AutoDev.Policy.Rules;

namespace AutoDev.Policy.Evaluation;

/// <summary>
/// Path classes for one repo (spec Sections 5.3 and 9.1): the default protected set plus the repo's
/// <c>ciExecutedPaths</c>, the PHI-fixture deny-list, tests, docs, generated and lock files. Protected and deny-list
/// matching ignores case, so a case-variant path on a case-insensitive checkout is still caught.
/// </summary>
public sealed class PathPolicy(ToolPolicy tools, RiskMap? riskMap)
{
    /// <summary>True for a protected build, test, CI or review path.</summary>
    public bool IsProtected(string path) =>
        Glob.MatchesAny(tools.ProtectedPaths, path, ignoreCase: true) ||
        (riskMap is not null && Glob.MatchesAny(riskMap.CiExecutedPaths, path, ignoreCase: true));

    /// <summary>True for a PHI fixture that agents may not read or write.</summary>
    public bool IsPhiFixture(string path) => Glob.MatchesAny(tools.PhiFixtureDenyList, path, ignoreCase: true);

    /// <summary>
    /// True for a PHI fixture, or for a directory whose every entry is one (for example <c>tests/fixtures/phi</c> under
    /// <c>**/fixtures/phi/**</c>), so listing or searching the directory itself is denied too.
    /// </summary>
    public bool IsPhiFixtureOrDirectory(string path) => IsPhiFixture(path) || IsPhiFixture(path.TrimEnd('/') + "/_");

    /// <summary>
    /// True when <paramref name="glob"/> aims at the PHI-fixture deny-list: a path spelled from the glob itself is a
    /// fixture or a deny-listed directory (<c>tests/fixtures/phi/**</c>, <c>**/*.phi.json</c>). A broad glob that merely
    /// could include a fixture (<c>src/**</c>, <c>**</c>) is not; <c>sandboxd</c> and the harness drop its fixture hits.
    /// </summary>
    public bool TargetsPhiFixtures(string glob) => Glob.Witnesses(glob).Any(IsPhiFixtureOrDirectory);

    /// <summary>The PHI-fixture deny-list globs, for tools that apply them themselves (rg globs, git pathspecs).</summary>
    public IReadOnlyList<string> PhiFixtureGlobs => tools.PhiFixtureDenyList;

    public bool IsTest(string path) => Glob.MatchesAny(tools.PathClasses.Tests, path);

    /// <summary>The test path globs (<c>pathClasses.tests</c>).</summary>
    public IReadOnlyList<string> TestGlobs => tools.PathClasses.Tests;

    public bool IsDocs(string path) => Glob.MatchesAny(tools.PathClasses.Docs, path);

    public bool IsGenerated(string path) => Glob.MatchesAny(tools.PathClasses.Generated, path);

    public bool IsLockFile(string path) => Glob.MatchesAny(tools.PathClasses.LockFiles, path);

    public bool IsMigration(string path) => Glob.MatchesAny(tools.PathClasses.Migrations, path);

    public bool IsPublicContract(string path) => Glob.MatchesAny(tools.PathClasses.PublicContracts, path);

    /// <summary>True for an MSBuild project file whose edits are checked for build logic.</summary>
    public static bool IsProjectFile(string path) =>
        path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".fsproj", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".vbproj", StringComparison.OrdinalIgnoreCase);

    /// <summary>True for the central package version file (its only allowed edit is a planned <c>PackageVersion</c>).</summary>
    public static bool IsCentralPackageFile(string path) => string.Equals(RepoPaths.FileName(path), "Directory.Packages.props", StringComparison.OrdinalIgnoreCase);

    /// <summary>The project's denied MSBuild elements.</summary>
    public IReadOnlyList<string> CsprojDeniedElements => tools.CsprojDeniedElements;
}
