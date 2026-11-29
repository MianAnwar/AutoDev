namespace AutoDev.Hosts.Workers;

/// <summary>
/// The libraries a worker role wires, each through its <c>AddAutoDev&lt;Area&gt;(config)</c> extension. A process calls each
/// area once, whatever number of roles needs it.
/// </summary>
[Flags]
public enum WorkerAreas
{
    /// <summary>No library.</summary>
    None = 0,

    /// <summary><c>AddAutoDevData</c>: stores and the artifact store (Integrations, GitHubWriter and FinOps add it themselves).</summary>
    Data = 1,

    /// <summary><c>AddAutoDevPolicy</c>: the evaluator and the policy and changeset-validation activities.</summary>
    Policy = 2,

    /// <summary><c>AddAutoDevIntegrations</c>: chat, Jira, ingest, artifacts, ledger, control, repo, work context, ops.</summary>
    Integrations = 4,

    /// <summary><c>AddAutoDevGitHubWriter</c>: the Writer App.</summary>
    GitHubWriter = 8,

    /// <summary><c>AddAutoDevFinOps</c>: cost reconciliation and the Admin API key.</summary>
    FinOps = 16,

    /// <summary><c>AddAutoDevLlmSteps</c>: the config bundle and the Claude client behind the gateway.</summary>
    LlmSteps = 32,

    /// <summary><c>AddAutoDevAgents</c>: the harness, the PEP and the sandbox gateway.</summary>
    Agents = 64,

    /// <summary><c>AddAutoDevSandbox</c>: the sandbox controller, <c>repo-fetcher</c> and <c>verify-runner</c>.</summary>
    Sandbox = 128,
}
