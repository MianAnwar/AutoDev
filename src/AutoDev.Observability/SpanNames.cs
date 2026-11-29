namespace AutoDev.Observability;

/// <summary>AutoDev span names (spec Section 7.2 span inventory).</summary>
public static class SpanNames
{
    public const string InboxInsert = "autodev.inbox.insert";
    public const string Dispatch = "autodev.dispatch";
    public const string IdentityResolve = "autodev.identity.resolve";
    public const string GateDecision = "autodev.gate.decision";
    public const string AgentTurn = "autodev.agent.turn";
    public const string SandboxExec = "autodev.sandbox.exec";
    public const string LlmGatewayAdmit = "autodev.llm_gateway.admit";
    public const string PolicyEvaluate = "autodev.policy.evaluate";
    public const string RedactionScan = "autodev.redaction.scan";
    public const string DlpScan = "autodev.dlp.scan";

    /// <summary><c>autodev.llm_step {step}</c>.</summary>
    public static string LlmStep(string step) => $"autodev.llm_step {step}";

    /// <summary><c>invoke_agent {agent}</c> (GenAI semconv, INTERNAL).</summary>
    public static string InvokeAgent(string agent) => $"invoke_agent {agent}";

    /// <summary><c>execute_tool {tool}</c> (GenAI semconv, INTERNAL).</summary>
    public static string ExecuteTool(string tool) => $"execute_tool {tool}";
}
