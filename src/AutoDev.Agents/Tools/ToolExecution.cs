namespace AutoDev.Agents.Tools;

/// <summary>The result of one executed tool, plus the signals the no-progress detector needs.</summary>
/// <param name="Output">Capped tool output (fenced as untrusted by the harness).</param>
/// <param name="FailingTests">For <c>run_tests</c>: the failing test names.</param>
public sealed record ToolExecution(string Output, bool IsError, bool WorkspaceChanged = false, IReadOnlyList<string>? FailingTests = null, string? Argv0 = null, int? ExitCode = null);
