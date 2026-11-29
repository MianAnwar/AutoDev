using AutoDev.Contracts.Model;

namespace AutoDev.Contracts;

/// <summary>
/// Temporal workflow type names (spec Sections 4.1 and 4.2). The workflow classes use their class names, which these
/// constants match; edge services use them for name-based client calls.
/// </summary>
public static class WorkflowTypes
{
    public const string Case = "CaseWorkflow";
    public const string HumanGate = "HumanGateWorkflow";
    public const string RepoCoordinator = "RepoCoordinatorWorkflow";
    public const string Intake = "IntakeWorkflow";
    public const string Investigation = "InvestigationWorkflow";
    public const string Planning = "PlanningWorkflow";
    public const string Implementation = "ImplementationWorkflow";
    public const string Verification = "VerificationWorkflow";
    public const string Publish = "PublishWorkflow";
    public const string Learning = "LearningWorkflow";
    public const string OpsSweeper = "OpsSweeperWorkflow";
    public const string SyntheticProbe = "SyntheticProbeWorkflow";
    public const string OutcomeSweep = "OutcomeSweepWorkflow";
    public const string OutboundPhiSweep = "OutboundPhiSweepWorkflow";
    public const string CostReconciliation = "CostReconciliationWorkflow";
    public const string Retention = "RetentionWorkflow";
    public const string PhaseReplay = "PhaseReplayWorkflow";
    public const string EvalSuite = "EvalSuiteWorkflow";

    /// <summary>The seven phase types; each phase run is its own trace (Section 7.2).</summary>
    public static IReadOnlyList<string> PhaseTypes { get; } =
        [Intake, Investigation, Planning, Implementation, Verification, Publish, Learning];

    /// <summary>The phase child type for <paramref name="phase"/>.</summary>
    public static string ForPhase(PhaseKind phase) => phase switch
    {
        PhaseKind.Intake => Intake,
        PhaseKind.Investigate => Investigation,
        PhaseKind.Plan => Planning,
        PhaseKind.Implement => Implementation,
        PhaseKind.Verify => Verification,
        PhaseKind.Publish => Publish,
        PhaseKind.Learn => Learning,
        _ => throw new ArgumentOutOfRangeException(nameof(phase), phase, null),
    };

    /// <summary>True when <paramref name="workflowType"/> is a phase child type.</summary>
    public static bool IsPhase(string workflowType) => PhaseTypes.Contains(workflowType);
}
