namespace AutoDev.Contracts.Model;

/// <summary>Naming and timing facts per phase (spec Sections 4.2, 6.2 and 10.6).</summary>
public static class PhaseKindExtensions
{
    /// <summary>The workflow-ID and log slug: intake, investigate, plan, implement, verify, publish, learn.</summary>
    public static string Slug(this PhaseKind phase) => phase switch
    {
        PhaseKind.Intake => "intake",
        PhaseKind.Investigate => "investigate",
        PhaseKind.Plan => "plan",
        PhaseKind.Implement => "implement",
        PhaseKind.Verify => "verify",
        PhaseKind.Publish => "publish",
        PhaseKind.Learn => "learn",
        _ => throw new ArgumentOutOfRangeException(nameof(phase), phase, null),
    };

    /// <summary>Plans are versioned (<c>v{n}</c>); every other phase counts attempts (<c>a{n}</c>).</summary>
    public static char AttemptPrefix(this PhaseKind phase) => phase == PhaseKind.Plan ? 'v' : 'a';

    /// <summary>The <c>{NN-phase}</c> storage folder of Section 6.2.</summary>
    public static string StorageFolder(this PhaseKind phase) => phase switch
    {
        PhaseKind.Intake => StoragePhases.Intake,
        PhaseKind.Investigate => StoragePhases.Investigate,
        PhaseKind.Plan => StoragePhases.Plan,
        PhaseKind.Implement => StoragePhases.Implement,
        PhaseKind.Verify => StoragePhases.Verify,
        PhaseKind.Publish => StoragePhases.Publish,
        PhaseKind.Learn => StoragePhases.Learn,
        _ => throw new ArgumentOutOfRangeException(nameof(phase), phase, null),
    };

    /// <summary>The phase soft deadline (Sections 4.2 and 10.6). At it the phase returns <c>Incomplete</c>.</summary>
    public static TimeSpan SoftDeadline(this PhaseKind phase) => phase switch
    {
        PhaseKind.Intake => TimeSpan.FromMinutes(10),
        PhaseKind.Investigate => TimeSpan.FromMinutes(90),
        PhaseKind.Plan => TimeSpan.FromMinutes(30),
        PhaseKind.Implement => TimeSpan.FromHours(2),
        PhaseKind.Verify => TimeSpan.FromMinutes(90),
        PhaseKind.Publish => TimeSpan.FromMinutes(30),
        PhaseKind.Learn => TimeSpan.FromMinutes(15),
        _ => throw new ArgumentOutOfRangeException(nameof(phase), phase, null),
    };

    /// <summary>The child's hard execution timeout: the soft deadline plus 15 min (Section 4.2).</summary>
    public static TimeSpan HardTimeout(this PhaseKind phase) => phase.SoftDeadline() + TimeSpan.FromMinutes(15);

    /// <summary>The Temporal workflow type name of the phase child.</summary>
    public static string WorkflowType(this PhaseKind phase) => WorkflowTypes.ForPhase(phase);
}
