using System.Collections.Concurrent;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using Temporalio.Client;

namespace AutoDev.Workflows.Tests.Support;

/// <summary>What the fake activities answer in one scenario, plus everything they observed.</summary>
public sealed class Scenario : IDisposable
{
    public TestKeys Keys { get; } = new();

    /// <summary>The environment client, for the lease fakes' signal-with-start to the repo coordinator.</summary>
    public ITemporalClient? Client { get; set; }

    // Intake and routing
    public AutonomyLevel Autonomy { get; set; } = AutonomyLevel.L2;
    public bool SecuritySensitive { get; set; }
    public string Kind { get; set; } = "bug";
    public int ClarifyRounds { get; set; }
    public double? DuplicateConfidence { get; set; }

    /// <summary>The bot-org fork owner the routing policy names; null models a policy without one.</summary>
    public string? ForkOwner { get; set; } = TestData.ForkOwner;

    // Planning and approval
    public int BlockingCritiques { get; set; }
    public RiskTier Tier { get; set; } = RiskTier.Medium;
    public int Quorum { get; set; } = 1;
    public IReadOnlyList<RoleSlot> RoleSlots { get; set; } = [];
    public IReadOnlyList<ActorRole> RequiredRoles { get; set; } = [ActorRole.PlanApprover, ActorRole.TechLead, ActorRole.ProductOwner];
    public Dictionary<string, IReadOnlyList<ActorRole>> Approvers { get; } = new(StringComparer.Ordinal)
    {
        [TestData.Approver] = [ActorRole.PlanApprover, ActorRole.TechLead],
        [TestData.ProductOwner] = [ActorRole.ProductOwner],
        [TestData.EngineeringManager] = [ActorRole.EngineeringManager],
    };
    public decimal CaseCapUsd { get; set; } = 40;

    // Agents, verification and publish
    public decimal ExploreCostUsd { get; set; } = 1.5m;
    public ConcurrentQueue<AgentRunStatus> Implementer { get; } = new();
    public ConcurrentQueue<bool> Verifications { get; } = new();
    public Func<int, Exception?>? ImplementerFault { get; set; }
    public Func<string, Exception?>? StepFault { get; set; }

    /// <summary>When set, the first Implementer run blocks until released, so a test can interrupt it.</summary>
    public TaskCompletionSource? BlockFirstImplementer { get; set; }

    /// <summary>The Implementer reports a re-acquired sandbox (<c>AgentRunResult.Sandbox</c>), as a retried attempt does.</summary>
    public bool ReacquireImplementerSandbox { get; set; }

    public PrLifecycle PrLifecycle { get; set; } = PrLifecycle.Open;
    public CiConclusion? Ci { get; set; }
    public long? CiRunId { get; set; }
    public string CiClass { get; set; } = "flaky";

    /// <summary>The lease request returns only after the coordinator's grant reached the case (a grant that beats the activity).</summary>
    public bool GrantBeforeLeaseRequestReturns { get; set; }

    /// <summary>Activities (by name) that wait until the test releases them, so a test can interleave a signal or an Update.</summary>
    public ConcurrentDictionary<string, TaskCompletionSource> Blocked { get; } = new(StringComparer.Ordinal);

    /// <summary>A fault the named activity throws (after any block) on its given call; null lets it run.</summary>
    public Func<string, int, Exception?>? ActivityFault { get; set; }

    private readonly ConcurrentDictionary<string, int> _calls = new(StringComparer.Ordinal);

    /// <summary>Blocks <paramref name="activity"/> until the returned source is completed.</summary>
    public TaskCompletionSource Block(string activity) =>
        Blocked.GetOrAdd(activity, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

    /// <summary>Runs the block and fault hooks of <paramref name="activity"/>.</summary>
    public async Task BeforeAsync(string activity, CancellationToken cancellationToken)
    {
        int call = _calls.AddOrUpdate(activity, 1, (_, n) => n + 1);
        if (Blocked.TryRemove(activity, out TaskCompletionSource? block)) await block.Task.WaitAsync(cancellationToken);
        if (ActivityFault?.Invoke(activity, call) is { } fault) throw fault;
    }

    // Control plane
    public bool BreakerOpen { get; set; }
    public List<KillSwitchState> Engaged { get; } = [];

    // Observations
    public ConcurrentQueue<(string Activity, string WorkflowId, object? Input)> Calls { get; } = new();
    public ConcurrentQueue<CaseTransitionRecord> Transitions { get; } = new();
    public ConcurrentQueue<(DateTimeOffset At, GateReminderRequest Request)> Reminders { get; } = new();
    public ConcurrentDictionary<string, byte> WorkflowIds { get; } = new(StringComparer.Ordinal);

    public int Count(string activity) => Calls.Count(c => c.Activity == activity);

    public IReadOnlyList<T> Inputs<T>(string activity) => [.. Calls.Where(c => c.Activity == activity).Select(c => c.Input).OfType<T>()];

    public IReadOnlyList<CaseStateName> States() => [.. Transitions.Select(t => t.To)];

    public void Dispose() => Keys.Dispose();
}
