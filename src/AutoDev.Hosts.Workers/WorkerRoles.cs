using System.Reflection;
using AutoDev.Activities.FinOps;
using AutoDev.Activities.GitHubWriter;
using AutoDev.Activities.Integrations;
using AutoDev.Activities.LlmSteps;
using AutoDev.Agents;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Catalog;
using AutoDev.Policy;
using AutoDev.Sandbox.Controller;

namespace AutoDev.Hosts.Workers;

/// <summary>
/// The eight worker roles, selected by <c>AutoDev:Worker:Roles</c> (a comma-separated value or a list). In Production each
/// Kubernetes deployment runs exactly one role, so each pod holds only that pool's credentials (spec Sections 3.1 and 3.2).
/// </summary>
public static class WorkerRoles
{
    /// <summary>The configuration key that selects the roles.</summary>
    public const string Section = "AutoDev:Worker:Roles";

    /// <summary>
    /// <c>autodev-integrations</c>: chat, Jira, redaction, policy, artifacts, ledger, leases, overlap and revision activities.
    /// Holds the Slack, Teams and Jira credentials only (spec Section 3.1); 30 activities per pod (Section 10.1).
    /// </summary>
    public static WorkerRole Integrations { get; } = new("integrations", TaskQueues.Integrations, "autodev-integrations", 30,
        WorkerAreas.Policy | WorkerAreas.Integrations,
        [.. IntegrationsServiceCollectionExtensions.ActivityInterfaces, typeof(IPolicyActivities)],
        worker => worker.AddAutoDevIntegrationActivities().AddAutoDevPolicyActivities());

    /// <summary>
    /// <c>autodev-github-writer</c>: the only GitHub write path and the only holder of the Writer App key; egress only through
    /// <c>autodev-github-proxy</c> (spec Section 3.1); 10 activities per pod (Section 10.1).
    /// </summary>
    public static WorkerRole GitHubWrite { get; } = new("github-write", TaskQueues.GitHubWrite, "autodev-github-writer", 10,
        WorkerAreas.GitHubWriter, [typeof(IGitHubActivities)], worker => worker.AddAutoDevGitHubWriterActivities());

    /// <summary>
    /// <c>autodev-finops</c>: cost reconciliation and Claude key rotation, the only holder of the Admin API key (spec Section
    /// 3.1); one activity at a time (Section 10.1).
    /// </summary>
    public static WorkerRole FinOps { get; } = new("finops", TaskQueues.FinOps, "autodev-finops", 1,
        WorkerAreas.FinOps, [typeof(IFinOpsActivities)], worker => worker.AddAutoDevFinOpsActivities());

    /// <summary>
    /// <c>autodev-llm-steps</c>: single schema-bound Claude calls through <c>autodev-llm-gateway</c> (spec Sections 3.1 and
    /// 11.5); 32 activities per pod (Section 10.1).
    /// </summary>
    public static WorkerRole Llm { get; } = new("llm", TaskQueues.Llm, "autodev-llm-steps", 32,
        WorkerAreas.Data | WorkerAreas.Policy | WorkerAreas.LlmSteps, [typeof(ILlmStepActivities)],
        worker => worker.AddAutoDevLlmStepActivities());

    /// <summary>
    /// <c>autodev-agent-runner</c>, deployment <c>agent-runner-explore</c>: Investigator, ImpactAnalyst and Reproducer
    /// (spec Sections 2.3 and 3.1); 4 runs per pod (Section 10.1).
    /// </summary>
    public static WorkerRole AgentsExplore { get; } = new("agents-explore", TaskQueues.AgentsExplore, "agent-runner-explore", 4,
        WorkerAreas.Data | WorkerAreas.Policy | WorkerAreas.LlmSteps | WorkerAreas.Agents, [typeof(IExploreAgentActivities)],
        worker => worker.AddAutoDevExploreAgentActivities());

    /// <summary>
    /// <c>autodev-agent-runner</c>, deployment <c>agent-runner-implement</c>: the Implementer (spec Sections 2.3 and 3.1);
    /// 4 runs per pod (Section 10.1).
    /// </summary>
    public static WorkerRole AgentsImplement { get; } = new("agents-implement", TaskQueues.AgentsImplement, "agent-runner-implement", 4,
        WorkerAreas.Data | WorkerAreas.Policy | WorkerAreas.LlmSteps | WorkerAreas.Agents, [typeof(IImplementAgentActivities)],
        worker => worker.AddAutoDevImplementAgentActivities());

    /// <summary>
    /// <c>autodev-sandbox-controller</c>, deployment <c>sandbox-controller</c>: pod lifecycle, repository pins and bundles,
    /// evidence checks and changeset extraction (spec Section 3.1), plus the internal attempt API for retried agent runs
    /// (Section 5.4). Every bind carries the policy bundle's PHI-fixture deny-list (finding HYG-1), so the role loads the
    /// policy. TODO(spec §3.1): <c>repo-fetcher</c> is meant to be its own deployment, the only one with GitHub egress
    /// and the <c>contents: read</c> token; the controller library runs the fetcher in process, so this role holds both today.
    /// </summary>
    public static WorkerRole Sandbox { get; } = new("sandbox", TaskQueues.Sandbox, "sandbox-controller", null,
        WorkerAreas.Data | WorkerAreas.Policy | WorkerAreas.Sandbox, [typeof(ISandboxActivities)], worker => worker.AddAutoDevSandboxActivities());

    /// <summary>
    /// <c>autodev-sandbox-controller</c>, deployment <c>verify-runner</c>: <c>ConfirmRepro</c> and <c>RunVerification</c> in
    /// fresh pods, and the deterministic <c>ValidateChangeset</c> (spec Sections 3.1 and 5.3); 8 runs per pod (Section 10.1).
    /// It builds its bundles through the same in-process fetcher as the sandbox role (see the TODO there).
    /// </summary>
    public static WorkerRole Verify { get; } = new("verify", TaskQueues.Verify, "verify-runner", 8,
        WorkerAreas.Data | WorkerAreas.Policy | WorkerAreas.Sandbox, [typeof(IVerifyActivities), typeof(IChangesetValidationActivities)],
        worker => worker.AddAutoDevVerifyActivities().AddAutoDevChangesetValidationActivities());

    /// <summary>Every role, in the order of <c>TaskQueues.All</c>.</summary>
    public static IReadOnlyList<WorkerRole> All { get; } = [Integrations, GitHubWrite, Llm, AgentsExplore, AgentsImplement, Sandbox, Verify, FinOps];

    /// <summary>The roles named in <see cref="Section"/>; throws when none is named or a name is unknown.</summary>
    public static IReadOnlyList<WorkerRole> FromConfiguration(IConfiguration config)
    {
        IConfigurationSection section = config.GetSection(Section);
        IEnumerable<string?> names = section.Value is { } value
            ? value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            : section.GetChildren().Select(child => child.Value?.Trim());
        var roles = new List<WorkerRole>();
        foreach (string? name in names)
        {
            WorkerRole role = All.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"Unknown role '{name}' in {Section}; known roles: {string.Join(", ", All.Select(r => r.Name))}");
            if (!roles.Contains(role)) roles.Add(role);
        }
        return roles.Count > 0 ? roles : throw new InvalidOperationException($"{Section} names no role; known roles: {string.Join(", ", All.Select(r => r.Name))}");
    }

    /// <summary>
    /// Mismatches between the roles and the activity catalog: an interface on a role whose queue differs from its
    /// <see cref="ActivityInterfaceAttribute.TaskQueue"/>, or a catalog interface that no role, or more than one, hosts.
    /// </summary>
    public static IReadOnlyList<string> CatalogMismatches()
    {
        var mismatches = new List<string>();
        foreach (WorkerRole role in All)
        {
            foreach (Type type in role.ActivityInterfaces)
            {
                string? queue = type.GetCustomAttribute<ActivityInterfaceAttribute>()?.TaskQueue;
                if (queue != role.TaskQueue) mismatches.Add($"{role.Name}: {type.Name} runs on {queue ?? "no queue"}, not {role.TaskQueue}");
            }
        }
        foreach (Type type in ActivityCatalog.Interfaces)
        {
            int hosts = All.Count(r => r.ActivityInterfaces.Contains(type));
            if (hosts != 1) mismatches.Add($"{type.Name} is hosted by {hosts} roles");
        }
        return mismatches;
    }
}
