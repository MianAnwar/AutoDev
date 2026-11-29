using AutoDev.Agents.Tools;
using AutoDev.Policy.Changesets;
using AutoDev.Policy.Evaluation;
using AutoDev.Policy.Paths;

namespace AutoDev.Agents.Pep;

/// <summary>
/// The Policy Enforcement Point (spec Sections 5.3, 5.4 and 9.1): every <c>tool_use</c> passes it before it reaches
/// <c>sandboxd</c>. It checks the allowlist, repo-relative paths, the PHI-fixture deny-list (read paths and fixture
/// directories, <c>search_code</c> globs aimed at fixtures, git revision paths and every <c>run_command</c> path
/// argument, finding HYG-1), protected build, test and CI paths (with the single planned <c>PackageVersion</c>
/// exception), MSBuild logic in project files, unplanned dependencies, write scope, test weakening and assertion
/// changes, and the <c>run_command</c> argv grammar. <c>ValidateChangeset</c> repeats the authoritative checks on the
/// extracted diff. Budget and kill-switch denials are the harness's, per tool call.
/// </summary>
public static class PolicyEnforcementPoint
{
    private static readonly HashSet<string> PathReadTools = new(StringComparer.Ordinal)
    {
        ToolNames.ReadFile, ToolNames.ListDir, ToolNames.GitLog, ToolNames.GitBlame, ToolNames.GitShow, ToolNames.RecordEvidence,
    };

    /// <summary>Evaluates one tool call. <paramref name="readExisting"/> returns a file's current content (null when absent).</summary>
    public static async Task<PepDecision> EvaluateAsync(string tool, ToolInput input, PepContext context, Func<string, Task<string?>> readExisting)
    {
        if (!context.AllowedTools.Contains(tool, StringComparer.Ordinal))
            return PepDecision.Deny(DenyReasons.NotAllowlisted, $"{tool} is not available to the {context.AgentName}");

        if (tool == ToolNames.GitShow && CheckRevision(input.String("sha"), context) is { } revision) return revision;
        if (PathReadTools.Contains(tool) || (tool == ToolNames.TextEditor && input.String("command") == "view"))
            return CheckReadPath(tool == ToolNames.ListDir && input.String("path") is "." or "" ? null : input.String("path"), context, allowRoot: tool == ToolNames.ListDir);

        switch (tool)
        {
            case ToolNames.SearchCode:
                // A glob aimed at the deny-list is denied; sandboxd skips fixture files under any other glob, and the
                // dispatcher drops any fixture hit before the model sees it (finding HYG-1).
                string? glob = input.String("pathGlob");
                if (string.IsNullOrEmpty(glob)) return PepDecision.Allow;
                if (glob.StartsWith('/') || glob.Contains("..", StringComparison.Ordinal))
                    return PepDecision.Deny(DenyReasons.NotAllowlisted, "pathGlob must be repo-relative");
                return context.Paths.TargetsPhiFixtures(glob)
                    ? PepDecision.Deny(DenyReasons.ProtectedPath, "PHI fixtures cannot be searched")
                    : PepDecision.Allow;
            case ToolNames.GitDiff:
            case ToolNames.RequestScopeChange:
                foreach (string raw in input.Strings("paths"))
                {
                    string? path = RepoPaths.Normalize(raw);
                    if (path is null) return PepDecision.Deny(DenyReasons.NotAllowlisted, "paths must be repo-relative");
                    if (tool == ToolNames.GitDiff && context.Paths.IsPhiFixtureOrDirectory(path))
                        return PepDecision.Deny(DenyReasons.ProtectedPath, "PHI fixtures cannot be read");
                }
                return PepDecision.Allow;
            case ToolNames.RunCommand:
                IReadOnlyList<string> argv = input.Strings("argv");
                if (argv is ["dotnet", "restore", ..] && !context.MirrorEgressAllowed)
                    return PepDecision.Deny(DenyReasons.EgressDenied, "packages were restored before the first turn; this run has no mirror egress");
                return ArgvGrammar.Check(argv, context.Paths);
            case ToolNames.WriteTestFile:
                return await CheckWriteAsync(input.String("path"), null, input.String("content") ?? "", replaceWhole: true, context, readExisting);
            case ToolNames.TextEditor:
                return input.String("command") switch
                {
                    "create" => await CheckWriteAsync(input.String("path"), null, input.String("file_text") ?? "", replaceWhole: true, context, readExisting),
                    "str_replace" => await CheckWriteAsync(input.String("path"), input.String("old_str") ?? "", input.String("new_str") ?? "", replaceWhole: false, context, readExisting),
                    "insert" => await CheckWriteAsync(input.String("path"), "", input.String("new_str") ?? "", replaceWhole: false, context, readExisting),
                    _ => PepDecision.Deny(DenyReasons.NotAllowlisted, "the editor supports view, create, str_replace and insert"),
                };
            default:
                return PepDecision.Allow;
        }
    }

    private static PepDecision CheckReadPath(string? raw, PepContext context, bool allowRoot)
    {
        if (raw is null && allowRoot) return PepDecision.Allow;
        string? path = RepoPaths.Normalize(raw);
        if (path is null) return PepDecision.Deny(DenyReasons.NotAllowlisted, "paths must be repo-relative and inside the workspace");
        if (context.Paths.IsPhiFixtureOrDirectory(path)) return PepDecision.Deny(DenyReasons.ProtectedPath, "PHI fixtures cannot be read");
        return PepDecision.Allow;
    }

    // git_show takes the commit and the path separately: a <rev>:<path> in sha would bypass the path check.
    private static PepDecision? CheckRevision(string? sha, PepContext context)
    {
        if (string.IsNullOrEmpty(sha) || !sha.Contains(':', StringComparison.Ordinal)) return null;
        return ArgvGrammar.CheckGitArgument(sha, context.Paths) is { Reason: DenyReasons.ProtectedPath } phi
            ? phi
            : PepDecision.Deny(DenyReasons.NotAllowlisted, "sha is a commit ID; pass the file as path");
    }

    private static async Task<PepDecision> CheckWriteAsync(string? raw, string? oldText, string newText, bool replaceWhole, PepContext context,
        Func<string, Task<string?>> readExisting)
    {
        string? path = RepoPaths.Normalize(raw);
        if (path is null) return PepDecision.Deny(DenyReasons.NotAllowlisted, "paths must be repo-relative and inside the workspace");
        PathPolicy paths = context.Paths;
        if (paths.IsPhiFixture(path)) return PepDecision.Deny(DenyReasons.ProtectedPath, "PHI fixtures cannot be written");

        string? existing = replaceWhole ? await readExisting(path) : null;
        (IReadOnlyList<string> removed, IReadOnlyList<string> added) = replaceWhole
            ? LineDelta.Between(existing ?? "", newText)
            : LineDelta.Between(oldText ?? "", newText);

        if (paths.IsProtected(path))
        {
            bool plannedPackageVersion = PathPolicy.IsCentralPackageFile(path) && BuildFileInspector.IsPlannedPackageVersionEdit(added, removed, context.PlannedDependencies);
            if (!plannedPackageVersion)
                return PepDecision.Deny(DenyReasons.ProtectedPath, "build, test, CI and review files are protected; request a scope change if the plan needs this");
        }

        bool writable = Glob.MatchesAny(context.WritableGlobs, path) || context.WritableFiles.Contains(path, StringComparer.Ordinal) ||
                        (context.TestsWritable && paths.IsTest(path)) || PathPolicy.IsCentralPackageFile(path) && context.PlannedDependencies.Count > 0;
        if (!writable) return PepDecision.Deny(DenyReasons.OutOfScope, "this path is outside the approved scope; use request_scope_change");

        if (PathPolicy.IsProjectFile(path))
        {
            if (BuildFileInspector.DeniedElements(added, paths.CsprojDeniedElements).Count > 0)
                return PepDecision.Deny(DenyReasons.ProtectedPath, "project files may not gain Target, Exec or UsingTask");
            if (BuildFileInspector.UnplannedPackages(added, context.PlannedDependencies).Count > 0)
                return PepDecision.Deny(DenyReasons.OutOfScope, "this dependency is not in the approved plan");
        }

        if (paths.IsTest(path) || TestWeakeningDetector.DeclaresTests(string.Join('\n', removed)))
        {
            TestChangeAnalysis tests = TestWeakeningDetector.Analyze(removed, added);
            if (tests.IsWeakening)
                return PepDecision.Deny(DenyReasons.TestWeakening, "deleting, skipping or emptying tests or assertions is not allowed");
            if (tests.AssertionsModified > 0 && !ListedAssertionChange(context, removed, added))
                return PepDecision.Deny(DenyReasons.AssertionChanged, "this existing assertion is not listed in the approved option's expectedTestChanges");
        }
        return PepDecision.Allow;
    }

    // A modified assertion is allowed when an expectedTestChanges entry's old value is removed and its new value added.
    private static bool ListedAssertionChange(PepContext context, IReadOnlyList<string> removed, IReadOnlyList<string> added) =>
        context.ExpectedTestChanges.Any(change =>
            removed.Any(l => l.Contains(change.OldExpected, StringComparison.Ordinal)) &&
            added.Any(l => l.Contains(change.NewExpected, StringComparison.Ordinal)));
}
