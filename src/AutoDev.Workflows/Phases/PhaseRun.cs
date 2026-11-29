using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Phases;
using AutoDev.Contracts.Temporal;
using Temporalio.Exceptions;
using Temporalio.Workflows;

namespace AutoDev.Workflows.Phases;

/// <summary>
/// One run of a phase workflow (spec Sections 4.2 and 4.7): tracks the soft deadline and passes the time left to every
/// activity as <c>ScheduleToCloseTimeout</c>, collects the artifacts written so far (the partial refs of
/// <c>Incomplete</c>) and the spend, and wraps the calls every phase makes. Workflow code only: no I/O.
/// </summary>
public sealed class PhaseRun
{
    private static readonly TimeSpan DeadlineTolerance = TimeSpan.FromSeconds(5);
    private readonly List<ArtifactRef> _produced = [];

    /// <summary>Starts the clock at <c>Workflow.UtcNow</c>.</summary>
    public PhaseRun(PhaseInput input)
    {
        Input = input;
        Scope = input.Scope();
        Deadline = Workflow.UtcNow + input.Budget.SoftDeadline;
    }

    public PhaseInput Input { get; }

    /// <summary>Where this attempt's artifacts go.</summary>
    public ArtifactScope Scope { get; }

    /// <summary>The soft deadline; at it the phase returns <c>Incomplete</c>.</summary>
    public DateTimeOffset Deadline { get; }

    /// <summary>Artifacts written by this run.</summary>
    public IReadOnlyList<ArtifactRef> Produced => _produced;

    /// <summary>Dollars spent by this run (LLM steps and agents).</summary>
    public decimal SpentUsd { get; private set; }

    /// <summary>Time left before the soft deadline.</summary>
    public TimeSpan Remaining => Deadline - Workflow.UtcNow;

    /// <summary>The parameters, or empty ones.</summary>
    public PhaseParameters Params => Input.Params();

    /// <summary>
    /// True once the run passed its point of no return (Publish's first GitHub write, Section 10.5): from then on its
    /// activities and its manifest are not cancelled with the case, so the result reaches the case (review finding WF-4).
    /// </summary>
    public bool Detached { get; private set; }

    /// <summary>
    /// Passes the point of no return. A cancellation requested before it stops the run here; after it the run finishes
    /// and returns its result.
    /// </summary>
    public void Detach()
    {
        Workflow.CancellationToken.ThrowIfCancellationRequested();
        Detached = true;
    }

    /// <summary>A copy of <paramref name="options"/> capped at the time left; throws when the deadline has passed.</summary>
    public ActivityOptions Within(ActivityOptions options)
    {
        TimeSpan remaining = Remaining;
        if (remaining <= TimeSpan.Zero) throw new SoftDeadlineReachedException();
        ActivityOptions capped = options.WithinDeadline(remaining);
        if (Detached) capped.CancellationToken = CancellationToken.None;
        return capped;
    }

    /// <summary>Agent options capped at the deadline, with the fairness key <c>{tenant}/{lob}</c> (Section 10.2).</summary>
    public ActivityOptions AgentOptions(AgentKind agent) =>
        Within(ActivityOptionsCatalog.ForAgent(agent)).WithFairness(Input.Tenant, Params.Routing?.Lobs.FirstOrDefault());

    /// <summary>True when <paramref name="exception"/> is the soft deadline, not a fault.</summary>
    public bool IsDeadline(Exception exception) => exception is SoftDeadlineReachedException
        || (Remaining <= DeadlineTolerance && exception is ActivityFailureException && FailureClassifier.RootErrorType(exception) == FailureClassifier.Timeout);

    /// <summary>The newest input of <paramref name="type"/>.</summary>
    public ArtifactRef? In(string type) => Input.Inputs.LastOrDefault(a => a.Type == type);

    /// <summary>Every input of <paramref name="type"/>, in order.</summary>
    public IReadOnlyList<ArtifactRef> All(string type) => [.. Input.Inputs.Where(a => a.Type == type)];

    /// <summary>The inputs of the given types that exist, in the order given.</summary>
    public IReadOnlyList<ArtifactRef> Pick(params string[] types) => [.. types.Select(In).OfType<ArtifactRef>()];

    /// <summary>Records artifacts written by this run.</summary>
    public void Keep(params ArtifactRef?[] refs)
    {
        foreach (ArtifactRef? artifact in refs)
        {
            if (artifact is not null && !_produced.Contains(artifact)) _produced.Add(artifact);
        }
    }

    /// <summary>Adds agent or step spend.</summary>
    public void Spend(decimal usd) => SpentUsd += usd;

    /// <summary>Runs one LLM step on <c>autodev.llm</c>; its outputs become this run's artifacts.</summary>
    public async Task<LlmStepResult> StepAsync(string step, IReadOnlyList<ArtifactRef> inputs)
    {
        LlmStepInput request = new(Scope, Input.Phase, Input.Attempt, step, LlmStepVersions.Pinned, IdempotencyKeys.InputSha256(inputs), inputs,
            Input.ConfigSnapshot);
        LlmStepResult result = await Workflow.ExecuteActivityAsync((ILlmStepActivities a) => a.RunLlmStepAsync(request), Within(ActivityOptionsCatalog.LlmStep));
        Spend(result.CostUsd);
        Keep(result.Output);
        Keep([.. result.SecondaryOutputs]);
        return result;
    }

    /// <summary>The output of <paramref name="result"/> (primary or secondary) of <paramref name="type"/>.</summary>
    public static ArtifactRef? Output(LlmStepResult result, string type) =>
        result.Output?.Type == type ? result.Output : result.SecondaryOutputs.FirstOrDefault(a => a.Type == type);

    /// <summary>Every output of <paramref name="result"/> of <paramref name="type"/>, in the order the step wrote them.</summary>
    public static IReadOnlyList<ArtifactRef> Outputs(LlmStepResult result, string type) =>
        [.. new[] { result.Output }.Concat(result.SecondaryOutputs).OfType<ArtifactRef>().Where(a => a.Type == type)];

    /// <summary>
    /// Screens redacted human texts with <c>content-safety-screen</c> and fails closed (Sections 5.2 and 6.4, review findings
    /// HYG-3 and HYG-4): only <see cref="ScreenVerdict.ModelInputs"/> may reach a model afterwards. A content failure of the
    /// step quarantines every text; an infrastructure failure propagates and parks the case. <paramref name="heuristicsFlagged"/>
    /// is the deterministic cross-check (<see cref="RedactionResult.InjectionSuspected"/>).
    /// </summary>
    public async Task<ScreenVerdict> ScreenAsync(IReadOnlyList<ArtifactRef> redacted, bool heuristicsFlagged = false)
    {
        LlmStepResult? screen;
        try
        {
            screen = await StepAsync(LlmStepIds.ContentSafetyScreen, redacted);
        }
        catch (ActivityFailureException e) when (ContentScreen.IsContentFailure(e))
        {
            screen = null;
        }
        ScreenVerdict verdict = ContentScreen.Assess(screen, redacted, heuristicsFlagged);
        if (!verdict.Flagged && verdict.FlagsRef is { } flags)
        {
            try
            {
                if (ContentScreen.RaisesRisk(await FactsAsync(flags))) verdict = verdict with { Reason = ScreenVerdict.FlagsRaiseRisk };
            }
            catch (ActivityFailureException e) when (!TemporalException.IsCanceledException(e) && !IsDeadline(e))
            {
                verdict = verdict with { Reason = ScreenVerdict.FlagsUnreadable };
            }
        }
        if (verdict.Reason is { } reason) Workflow.Logger.ScreenFailedClosed(Input.CaseId, reason, verdict.Withheld);
        return verdict;
    }

    /// <summary>Reads routing facts from a structured step artifact (see <see cref="IArtifactFactsActivities"/>).</summary>
    public Task<ArtifactFacts> FactsAsync(ArtifactRef artifact, string? optionId = null, RepoPin? pin = null)
    {
        ArtifactFactsRequest request = new(artifact, optionId, pin);
        return Workflow.ExecuteActivityAsync((IArtifactFactsActivities a) => a.ReadArtifactFactsAsync(request), Within(ActivityOptionsCatalog.ArtifactIo));
    }

    /// <summary>
    /// Acquires a single-use sandbox at the pin, optionally restored from a stored patch. A writable pod binds
    /// <paramref name="writableScope"/>; empty means the mode's default.
    /// </summary>
    public Task<SandboxLease> AcquireSandboxAsync(string runId, SandboxMode mode, RepoPin pin, ArtifactRef? patch = null, bool mirrorEgress = false,
        IReadOnlyList<string>? writableScope = null)
    {
        SandboxRequest request = new(Scope, runId, 1, mode, pin, patch, mirrorEgress) { WritableScope = writableScope ?? [] };
        return Workflow.ExecuteActivityAsync((ISandboxActivities a) => a.AcquireSandboxAsync(request), Within(ActivityOptionsCatalog.SandboxAcquire));
    }

    /// <summary>Destroys a sandbox, even after a cancellation request (pods are single-use).</summary>
    public async Task ReleaseSandboxAsync(SandboxLease? sandbox)
    {
        if (sandbox is null) return;
        SandboxReleaseRequest request = new(Input.Tenant, Input.CaseId, sandbox.SandboxId);
        ActivityOptions options = ActivityOptionsCatalog.Sandbox;
        options.CancellationToken = CancellationToken.None;
        try
        {
            await Workflow.ExecuteActivityAsync((ISandboxActivities a) => a.ReleaseSandboxAsync(request), options);
        }
        catch (ActivityFailureException e) when (!TemporalException.IsCanceledException(e))
        {
            // The controller destroys idle pods at their TTL; the case releases every sandbox again on its next wait.
        }
    }

    /// <summary>A fresh agent run ID <c>ar_{ULID}</c> from deterministic workflow entropy.</summary>
    public static string NewAgentRunId() => Identifiers.AgentRunId(Workflow.UtcNow, Workflow.NewGuid());

    /// <summary>The agent input with the catalog budget for <paramref name="agent"/>.</summary>
    public AgentRunInput AgentInput(AgentKind agent, string runId, Effort effort, IReadOnlyList<ArtifactRef> inputs, RepoPin pin, SandboxLease sandbox) => new()
    {
        AgentRunId = runId,
        Agent = agent,
        Scope = Scope,
        Effort = effort,
        Inputs = inputs,
        ConfigSnapshot = Input.ConfigSnapshot,
        Pin = pin,
        Sandbox = sandbox,
        Budget = AgentCatalog.Get(agent).Budget,
    };

    /// <summary>Writes the attempt's <c>manifest.json</c> once, with the outcome variant (Section 6.3).</summary>
    public async Task WriteManifestAsync(string outcomeKind)
    {
        AttemptManifestRequest request = new(Scope, Workflow.Info.WorkflowId, Workflow.Info.RunId, [.. _produced], outcomeKind);
        // Not capped at the soft deadline: the manifest of an Incomplete run is still written (the hard timeout is 15 min later).
        ActivityOptions options = ActivityOptionsCatalog.ArtifactIo;
        if (Detached) options.CancellationToken = CancellationToken.None;
        ArtifactRef manifest = await Workflow.ExecuteActivityAsync((IArtifactActivities a) => a.WriteManifestAsync(request), options);
        Keep(manifest);
    }
}
