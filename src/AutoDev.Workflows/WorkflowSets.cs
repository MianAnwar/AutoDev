using AutoDev.Workflows.Cases;
using AutoDev.Workflows.Coordination;
using AutoDev.Workflows.Gates;
using AutoDev.Workflows.Ops;
using AutoDev.Workflows.Phases;

namespace AutoDev.Workflows;

/// <summary>
/// The workflow types each worker deployment registers (spec Sections 4.8 and 11.5). The replay runner and the replay
/// tests use the same lists, so a replay always covers what production runs.
/// </summary>
/// <remarks>TODO(spec §4.2): PhaseReplayWorkflow and EvalSuiteWorkflow run in other namespaces and are not built yet.</remarks>
public static class WorkflowSets
{
    /// <summary><c>autodev.orchestration</c>: deployment <c>autodev-orchestrator</c>.</summary>
    public static IReadOnlyList<Type> Orchestration { get; } = [typeof(CaseWorkflow), typeof(HumanGateWorkflow), typeof(RepoCoordinatorWorkflow)];

    /// <summary>The seven phase workflows on <c>autodev.phases</c>.</summary>
    public static IReadOnlyList<Type> Phases { get; } =
    [
        typeof(IntakeWorkflow), typeof(InvestigationWorkflow), typeof(PlanningWorkflow), typeof(ImplementationWorkflow),
        typeof(VerificationWorkflow), typeof(PublishWorkflow), typeof(LearningWorkflow),
    ];

    /// <summary>The operations workflows run by Temporal Schedules on <c>autodev.phases</c>.</summary>
    public static IReadOnlyList<Type> Operations { get; } =
    [
        typeof(OpsSweeperWorkflow), typeof(SyntheticProbeWorkflow), typeof(OutcomeSweepWorkflow), typeof(OutboundPhiSweepWorkflow),
        typeof(CostReconciliationWorkflow), typeof(RetentionWorkflow),
    ];

    /// <summary>Every workflow type in this assembly.</summary>
    public static IReadOnlyList<Type> All { get; } = [.. Orchestration, .. Phases, .. Operations];
}
