using AutoDev.Contracts.Model;

namespace AutoDev.Contracts;

/// <summary>Every Temporal task queue in the spec (Sections 2.1, 2.3 and the 12.1 actor-to-queue table).</summary>
public static class TaskQueues
{
    /// <summary><c>CaseWorkflow</c>, <c>HumanGateWorkflow</c>, <c>RepoCoordinatorWorkflow</c>.</summary>
    public const string Orchestration = "autodev.orchestration";

    /// <summary>The seven phase workflows plus the ops workflows.</summary>
    public const string Phases = "autodev.phases";

    /// <summary>Chat, Jira, redaction and DLP, policy, artifacts, ledger, leases, overlap and revision activities.</summary>
    public const string Integrations = "autodev.integrations";

    /// <summary>The only GitHub write path (Writer App, through <c>autodev-github-proxy</c>), plus <c>FetchPrState</c>.</summary>
    public const string GitHubWrite = "autodev.github-write";

    /// <summary>Every single-call LLM step (<c>RunLlmStep</c>).</summary>
    public const string Llm = "autodev.llm";

    /// <summary>Investigator, ImpactAnalyst and Reproducer (<c>agent-runner-explore</c>).</summary>
    public const string AgentsExplore = "autodev.agents.explore";

    /// <summary>Implementer (<c>agent-runner-implement</c>).</summary>
    public const string AgentsImplement = "autodev.agents.implement";

    /// <summary><c>PinRepo</c>, <c>BuildRepoMap</c>, <c>AcquireSandbox</c>, <c>ReleaseSandbox</c>, <c>ValidateEvidence</c>, <c>ExtractChangeset</c>.</summary>
    public const string Sandbox = "autodev.sandbox";

    /// <summary><c>ConfirmRepro</c>, <c>RunVerification</c>, <c>ValidateChangeset</c> (fresh pods).</summary>
    public const string Verify = "autodev.verify";

    /// <summary>Cost reconciliation and Claude key rotation; the only holder of the Admin API key.</summary>
    public const string FinOps = "autodev.finops";

    /// <summary>All queues, in the order above.</summary>
    public static IReadOnlyList<string> All { get; } =
        [Orchestration, Phases, Integrations, GitHubWrite, Llm, AgentsExplore, AgentsImplement, Sandbox, Verify, FinOps];

    /// <summary>The per-agent queue from the Section 12.1 lookup table.</summary>
    public static string ForAgent(AgentKind agent) => agent == AgentKind.Implementer ? AgentsImplement : AgentsExplore;
}
