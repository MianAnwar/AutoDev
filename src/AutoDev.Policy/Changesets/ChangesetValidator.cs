using AutoDev.Contracts.Activities;
using AutoDev.Policy.Evaluation;
using AutoDev.Policy.Paths;
using AutoDev.Policy.Rules;

namespace AutoDev.Policy.Changesets;

/// <summary>
/// The authoritative, deterministic checks of <c>ValidateChangeset</c> (spec Sections 5.3 and 9.1) on a parsed
/// <c>impl.changeset</c>: file shape (symlinks, gitlinks, <c>.gitmodules</c>, mode changes, binary, LFS, size),
/// Trojan-source Unicode, scope against the approved plan, protected paths and build logic, unplanned dependencies,
/// test weakening, secrets, generated and lock files, and hard diff-size limits. Violations carry codes and paths only.
/// </summary>
public sealed class ChangesetValidator(PolicyEvaluator policy)
{
    /// <summary>Every violation in <paramref name="diff"/>, in file order.</summary>
    public PolicyResult<IReadOnlyList<ChangesetViolation>> Validate(ParsedDiff diff, ChangesetFacts facts)
    {
        var trace = new ReasonTrace();
        var violations = new List<ChangesetViolation>();
        void Reject(string code, string path)
        {
            if (!violations.Any(v => v.Code == code && v.Path == path)) violations.Add(new ChangesetViolation(code, path));
        }

        PathPolicy paths = policy.Paths(facts.Repo);
        ChangesetLimits limits = policy.Bundle.Budgets.Changeset;
        var inScope = new HashSet<string>(facts.ApprovedScope.Concat(facts.NewFiles), StringComparer.Ordinal);

        if (diff.DiffLines > limits.MaxDiffLines) Reject(PolicyViolationCodes.DiffTooLarge, "*");
        if (diff.Files.Count > limits.MaxFilesChanged) Reject(PolicyViolationCodes.TooManyFiles, "*");

        foreach (DiffFile file in diff.Files)
        {
            foreach (string path in file.OldPath is { } old && old != file.Path ? new[] { old, file.Path } : [file.Path])
            {
                if (RepoPaths.Normalize(path) != path) { Reject(ChangesetViolationCodes.OutOfScope, path); continue; }
                if (RepoPaths.FileName(path) == ".gitmodules") Reject(ChangesetViolationCodes.Gitmodules, path);
                if (!inScope.Contains(path) && !paths.IsTest(path)) Reject(ChangesetViolationCodes.OutOfScope, path);
                if (paths.IsProtected(path) && !IsAllowedProtectedEdit(file, path, facts)) Reject(ChangesetViolationCodes.ProtectedPath, path);
                if (paths.IsPhiFixture(path)) Reject(ChangesetViolationCodes.ProtectedPath, path);
                if (paths.IsGenerated(path) && !inScope.Contains(path)) Reject(PolicyViolationCodes.GeneratedFile, path);
                if (paths.IsLockFile(path) && facts.PlannedDependencies.Count == 0) Reject(PolicyViolationCodes.LockFile, path);
            }

            if (file.IsSymlink) Reject(ChangesetViolationCodes.Symlink, file.Path);
            if (file.IsGitlink) Reject(ChangesetViolationCodes.Gitlink, file.Path);
            if (file.HasModeChange && !facts.AllowedModeChanges.Contains(file.Path, StringComparer.Ordinal)) Reject(ChangesetViolationCodes.ModeChange, file.Path);
            if (file.Binary) Reject(ChangesetViolationCodes.Binary, file.Path);
            if (file.IsLfsPointer) Reject(ChangesetViolationCodes.Lfs, file.Path);
            if (file.AddedBytes > limits.MaxFileBytes) Reject(ChangesetViolationCodes.FileTooLarge, file.Path);

            foreach (DiffLine line in file.Added)
            {
                foreach (string code in UnicodeScanner.Scan(line.Text)) Reject(code, file.Path);
                if (SecretScanner.Scan(line.Text).Any())
                {
                    Reject(PolicyViolationCodes.Secret, file.Path);
                    trace.Add("changeset.secret", $"{file.Path}:{line.Number}");
                }
            }

            var added = file.Added.Select(l => l.Text).ToList();
            var removed = file.Removed.Select(l => l.Text).ToList();
            if (PathPolicy.IsProjectFile(file.Path))
            {
                if (BuildFileInspector.DeniedElements(added, paths.CsprojDeniedElements).Count > 0) Reject(PolicyViolationCodes.BuildLogic, file.Path);
                if (BuildFileInspector.UnplannedPackages(added, facts.PlannedDependencies).Count > 0) Reject(ChangesetViolationCodes.UnplannedDependency, file.Path);
            }
            if (PathPolicy.IsCentralPackageFile(file.Path) && BuildFileInspector.UnplannedPackages(added, facts.PlannedDependencies).Count > 0)
                Reject(ChangesetViolationCodes.UnplannedDependency, file.Path);

            if (paths.IsTest(file.Path) || TestWeakeningDetector.DeclaresTests(string.Join('\n', removed)))
            {
                TestChangeAnalysis tests = file.Kind == DiffFileKind.Deleted && TestWeakeningDetector.DeclaresTests(string.Join('\n', removed))
                    ? new TestChangeAnalysis(1, 0, 0, 0)
                    : TestWeakeningDetector.Analyze(removed, added);
                if (tests.IsWeakening) Reject(PolicyViolationCodes.TestWeakening, file.Path);
                if (tests.AssertionsModified > 0) trace.Add("changeset.assertion_changed", $"{file.Path}:{tests.AssertionsModified}");
            }
        }

        trace.Add("changeset.result", $"files={diff.Files.Count};lines={diff.DiffLines};violations={violations.Count}");
        return new(violations, trace.Steps);
    }

    // The single exception to protected build files: a planned PackageVersion entry in Directory.Packages.props.
    private static bool IsAllowedProtectedEdit(DiffFile file, string path, ChangesetFacts facts) =>
        PathPolicy.IsCentralPackageFile(path) && file.Kind == DiffFileKind.Modified &&
        BuildFileInspector.IsPlannedPackageVersionEdit(file.Added.Select(l => l.Text).ToList(), file.Removed.Select(l => l.Text).ToList(), facts.PlannedDependencies);
}
