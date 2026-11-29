namespace AutoDev.Agents.Tools;

/// <summary>Agent tool names (spec Section 5.3); each maps to a <c>sandboxd</c> RPC or a harness control action.</summary>
public static class ToolNames
{
    public const string SearchCode = "search_code";
    public const string ReadFile = "read_file";
    public const string ListDir = "list_dir";
    public const string GitLog = "git_log";
    public const string GitBlame = "git_blame";
    public const string GitShow = "git_show";
    public const string GitDiff = "git_diff";
    // TODO(spec §5.3): query_logs (approved KQL templates over sanitized tables), enabled per service after Privacy sign-off.
    public const string RecordEvidence = "record_evidence";
    public const string WriteTestFile = "write_test_file";
    /// <summary>The Anthropic-defined text editor (<c>ToolTextEditor20250728</c>).</summary>
    public const string TextEditor = "str_replace_based_edit_tool";
    public const string RunBuild = "run_build";
    public const string RunTests = "run_tests";
    public const string RunFormat = "run_format";
    public const string RunCommand = "run_command";
    public const string RequestScopeChange = "request_scope_change";
    public const string SubmitInvestigation = "submit_investigation";
    public const string SubmitImpact = "submit_impact";
    public const string SubmitRepro = "submit_repro";
    public const string SubmitChange = "submit_change";

    /// <summary>True for a terminal <c>submit_*</c> tool.</summary>
    public static bool IsSubmit(string name) => name.StartsWith("submit_", StringComparison.Ordinal);

    /// <summary>Tools that execute in the sandbox.</summary>
    public static bool IsExecute(string name) => name is RunBuild or RunTests or RunFormat or RunCommand;
}
