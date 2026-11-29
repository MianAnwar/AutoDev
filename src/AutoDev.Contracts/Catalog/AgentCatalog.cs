using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Catalog;

/// <summary>The four agents and the limits shared by every agent run (spec Sections 5.1, 5.3 and 5.5).</summary>
public static class AgentCatalog
{
    /// <summary>Model for every agent and step unless a Model Change Record says otherwise.</summary>
    public const string Model = "claude-opus-5-5";

    /// <summary>Max output tokens per agent turn (64K, streamed).</summary>
    public const int MaxTokensPerTurn = 64_000;

    /// <summary>Above this many context tokens the run ends with <c>ContextExhausted</c>.</summary>
    public const int ContextLimitTokens = 600_000;

    /// <summary>Hand-off notes cap.</summary>
    public const int HandoffNotesMaxChars = 2_000;

    /// <summary>Tool output cap.</summary>
    public const int ToolOutputMaxChars = 30_000;

    /// <summary>Windowed reads.</summary>
    public const int ReadFileMaxLines = 400;

    /// <summary>PEP denials that end the run with <c>injection_suspected</c>.</summary>
    public const int PolicyDenialLimit = 5;

    /// <summary>At this fraction of any budget the harness appends the "finish and submit" system message.</summary>
    public const double NudgeAtBudgetFraction = 0.8;

    /// <summary>Background heartbeat period for the whole activity.</summary>
    public static readonly TimeSpan HeartbeatEvery = TimeSpan.FromSeconds(30);

    /// <summary>Timeout of one <c>run_command</c>.</summary>
    public static readonly TimeSpan CommandTimeout = TimeSpan.FromMinutes(10);

    private static readonly IReadOnlyDictionary<AgentKind, AgentDefinition> Definitions = new Dictionary<AgentKind, AgentDefinition>
    {
        [AgentKind.Investigator] = new(AgentKind.Investigator, "investigator", ActivityNames.RunInvestigatorAgent, TaskQueues.AgentsExplore,
            nameof(ActivityOptionsCatalog.InvestigatorAgent), new AgentBudget(40, 2_000_000, TimeSpan.FromMinutes(25), 6m),
            [Effort.Medium], SandboxMode.ReadOnly, "submit_investigation", ArtifactTypes.InvestigationReport),
        [AgentKind.ImpactAnalyst] = new(AgentKind.ImpactAnalyst, "impact-analyst", ActivityNames.RunImpactAnalystAgent, TaskQueues.AgentsExplore,
            nameof(ActivityOptionsCatalog.ImpactAnalystAgent), new AgentBudget(35, 1_800_000, TimeSpan.FromMinutes(25), 5m),
            [Effort.Medium], SandboxMode.ReadOnly, "submit_impact", ArtifactTypes.ImpactAnalysis),
        [AgentKind.Reproducer] = new(AgentKind.Reproducer, "reproducer", ActivityNames.RunReproducerAgent, TaskQueues.AgentsExplore,
            nameof(ActivityOptionsCatalog.ReproducerAgent), new AgentBudget(30, 1_200_000, TimeSpan.FromMinutes(25), 4m),
            [Effort.Medium], SandboxMode.TestsOverlay, "submit_repro", ArtifactTypes.ReproPatch),
        // VERIFY(spec §4.5): xhigh needs the C# Effort enum to expose it; the fallback for attempt 3 is High.
        [AgentKind.Implementer] = new(AgentKind.Implementer, "implementer", ActivityNames.RunImplementerAgent, TaskQueues.AgentsImplement,
            nameof(ActivityOptionsCatalog.ImplementerAgent), new AgentBudget(60, 3_500_000, TimeSpan.FromMinutes(45), 10m),
            [Effort.Medium, Effort.High, Effort.XHigh], SandboxMode.Writable, "submit_change", ArtifactTypes.ImplChangeset),
    };

    /// <summary>Every agent.</summary>
    public static IReadOnlyCollection<AgentDefinition> All => Definitions.Values.ToList();

    /// <summary>The definition of <paramref name="agent"/>.</summary>
    public static AgentDefinition Get(AgentKind agent) => Definitions[agent];
}
