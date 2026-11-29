namespace AutoDev.Observability;

/// <summary>Span and log attribute keys (spec Sections 7.1 to 7.3). Values are metadata only.</summary>
public static class TelemetryAttributes
{
    public const string CaseId = "autodev.case_id";
    public const string Tenant = "autodev.tenant";
    public const string ErrorCode = "autodev.error_code";
    public const string GateId = "autodev.gate_id";
    public const string Decision = "autodev.decision";
    public const string Validator = "autodev.validator";
    public const string InboxKey = "autodev.inbox.key";
    public const string InboxDuplicate = "autodev.inbox.duplicate";
    public const string IdentitySource = "autodev.identity.source";
    public const string Effort = "autodev.effort";
    public const string StepVersion = "autodev.step_version";
    public const string PromptSha256 = "autodev.prompt_sha256";
    public const string AgentVersion = "autodev.agent.version";
    public const string Turns = "autodev.turns";
    public const string ToolCalls = "autodev.tool_calls";
    public const string BudgetRemainingUsd = "autodev.budget.remaining_usd";
    public const string Turn = "autodev.turn";
    public const string StopReason = "autodev.stop_reason";
    public const string ToolDecision = "autodev.tool.decision";
    public const string ToolDenyReason = "autodev.tool.deny_reason";
    public const string SandboxId = "autodev.sandbox.id";
    public const string ExecArgv0 = "autodev.exec.argv0";
    public const string ExecExitCode = "autodev.exec.exit_code";
    public const string Lane = "autodev.lane";
    public const string PolicyVersion = "autodev.policy_version";
    public const string PolicyRule = "autodev.policy.rule";
    public const string PolicyDecision = "autodev.policy.decision";
    public const string DlpVerdict = "autodev.dlp.verdict";
    public const string ArtifactId = "autodev.artifact_id";

    // OpenTelemetry GenAI conventions v0.1.0 (Section 7.2): gen_ai.provider.name, never gen_ai.system.
    public const string GenAiOperationName = "gen_ai.operation.name";
    public const string GenAiProviderName = "gen_ai.provider.name";
    public const string GenAiAgentName = "gen_ai.agent.name";
    public const string GenAiConversationId = "gen_ai.conversation.id";
    public const string GenAiToolName = "gen_ai.tool.name";
    public const string GenAiToolCallId = "gen_ai.tool.call.id";
    public const string GenAiToolType = "gen_ai.tool.type";

    // Exception attributes: only the type and the AutoDev code are ever exported (Section 7.3).
    public const string ExceptionType = "exception.type";
    public const string ExceptionMessage = "exception.message";
    public const string ExceptionStacktrace = "exception.stacktrace";
    public const string ErrorType = "error.type";
}
