using AutoDev.Contracts;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using AutoDev.Workflows.Cases;
using AutoDev.Workflows.Gates;
using Temporalio.Api.Enums.V1;
using Temporalio.Api.OperatorService.V1;
using Temporalio.Client;
using Temporalio.Testing;
using Temporalio.Worker;

namespace AutoDev.Workflows.Tests.Support;

/// <summary>
/// A time-skipping Temporal test server with one worker per task queue: the real workflows on
/// <c>autodev.orchestration</c> and <c>autodev.phases</c>, and <see cref="FakeActivities"/> registered by interface type on
/// every activity queue (spec Section 11.6). Time skips only while a test awaits a workflow result or calls
/// <see cref="SkipAsync"/>; polling a query never moves time.
/// </summary>
public sealed class CaseHarness : IAsyncDisposable
{
    private static readonly TimeSpan PollFor = TimeSpan.FromSeconds(60);
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Task> _workers = [];

    private CaseHarness(WorkflowEnvironment env, Scenario scenario)
    {
        Env = env;
        Scenario = scenario;
    }

    public WorkflowEnvironment Env { get; }
    public Scenario Scenario { get; }
    public ITemporalClient Client => Env.Client;
    public TestKeys Keys => Scenario.Keys;

    /// <summary>
    /// Starts the server, registers the AutoDev search attributes and starts every worker. <paramref name="probes"/> are
    /// test-only workflows registered on <c>autodev.orchestration</c> beside the real ones.
    /// </summary>
    public static async Task<CaseHarness> StartAsync(Scenario? scenario = null, params Type[] probes)
    {
        WorkflowEnvironment env = await WorkflowEnvironment.StartTimeSkippingAsync();
        var request = new AddSearchAttributesRequest { Namespace = env.Client.Options.Namespace };
        foreach (Temporalio.Common.SearchAttributeKey key in AutoDevSearchAttributes.All) request.SearchAttributes[key.Name] = key.ValueType;
        await env.Client.Connection.OperatorService.AddSearchAttributesAsync(request);

        var harness = new CaseHarness(env, scenario ?? new Scenario());
        harness.Scenario.Client = env.Client;
        var fakes = new FakeActivities(harness.Scenario);
        var orchestration = new TemporalWorkerOptions(TaskQueues.Orchestration);
        foreach (Type type in WorkflowSets.Orchestration.Concat(probes)) orchestration.AddWorkflow(type);
        var phases = new TemporalWorkerOptions(TaskQueues.Phases);
        foreach (Type type in WorkflowSets.Phases.Concat(WorkflowSets.Operations)) phases.AddWorkflow(type);
        var options = new List<TemporalWorkerOptions> { orchestration, phases };
        foreach ((string queue, Type[] interfaces) in FakeActivities.ByQueue)
        {
            var activities = new TemporalWorkerOptions(queue);
            foreach (Type contract in interfaces) activities.AddAllActivities(contract, fakes);
            options.Add(activities);
        }
        foreach (TemporalWorkerOptions option in options)
        {
            var worker = new TemporalWorker(env.Client, option);
            harness._workers.Add(Task.Run(async () =>
            {
                using (worker)
                {
                    try
                    {
                        await worker.ExecuteAsync(harness._stop.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        // Shutting down at the end of the test.
                    }
                }
            }));
        }
        return harness;
    }

    public async Task<DateTimeOffset> NowAsync() => await Env.GetCurrentTimeAsync();

    /// <summary>Skips server time (the case waits on timers meanwhile).</summary>
    public async Task SkipAsync(TimeSpan time)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        limit.CancelAfter(PollFor);
        await Env.DelayAsync(time, limit.Token);
    }

    /// <summary>
    /// Skips server time a day at a time until the case leaves <paramref name="state"/>.
    /// VERIFY(spec §11.6): on the 1.22 test server, server time stops once a run started by update-with-start closes, so
    /// the sleep that spans the close never returns; each step is bounded in real time and the state decides.
    /// </summary>
    public async Task<CaseStatus> SkipWhileAsync(WorkflowHandle<CaseWorkflow> handle, CaseStateName state, int maxDays = 10)
    {
        for (int day = 0; day < maxDays; day++)
        {
            using var step = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            step.CancelAfter(TimeSpan.FromSeconds(3));
            try
            {
                await Env.DelayAsync(TimeSpan.FromDays(1), step.Token);
            }
            catch (Exception e) when (e is OperationCanceledException or Temporalio.Exceptions.RpcException && step.IsCancellationRequested)
            {
                // The case closed during this step (see above).
            }
            CaseStatus status = await WaitForAsync(handle, _ => true, "status");
            if (status.State != state) return status;
        }
        throw new TimeoutException($"Still {state} after {maxDays} days");
    }

    /// <summary>
    /// Starts a case the way the dispatcher does: update-with-start of <c>RegisterMessage</c> (update ID = inbox ID), so
    /// the handler runs before the run method (spec Section 4.9). A thread reply in a thread with no case yet starts one
    /// the same way (<paramref name="kind"/> = <c>ThreadReply</c>).
    /// </summary>
    public async Task<StartedCase> StartCaseAsync(string caseId, bool synthetic = false, InboundMessageKind kind = InboundMessageKind.FirstMessage)
    {
        DateTimeOffset now = await NowAsync();
        CaseStart start = TestData.Start(caseId, now, synthetic);
        InboundMessage first = await SignedMessageAsync(start, start.InboxRef, kind);
        CaseAck ack = await RegisterWithStartAsync(start, first);
        WorkflowHandle<CaseWorkflow> handle = Client.GetWorkflowHandle<CaseWorkflow>(start.WorkflowId);
        string firstRunId = (await handle.DescribeAsync()).RunId!;
        return new StartedCase(handle, ack, start, first, firstRunId);
    }

    /// <summary>One update-with-start call; a redelivery with the same inbox ID attaches to the existing case and update.</summary>
    public async Task<CaseAck> RegisterWithStartAsync(CaseStart start, InboundMessage message)
    {
        var startOperation = WithStartWorkflowOperation.Create((CaseWorkflow wf) => wf.RunAsync(start),
            new WorkflowOptions(start.WorkflowId, TaskQueues.Orchestration)
            {
                IdConflictPolicy = WorkflowIdConflictPolicy.UseExisting,
                IdReusePolicy = WorkflowIdReusePolicy.RejectDuplicate,
            });
        CaseAck ack = await Client.ExecuteUpdateWithStartWorkflowAsync((CaseWorkflow wf) => wf.RegisterMessageAsync(message),
            new WorkflowUpdateWithStartOptions(message.InboxId, startOperation));
        // VERIFY(spec §11.3): on the 1.22 time-skipping server, awaiting the result of a run started by update-with-start does
        // not skip time automatically (a plain start plus update does). Tests that need long timers call SkipAsync instead.
        return ack;
    }

    /// <summary>A dispatcher-signed inbound message.</summary>
    public async Task<InboundMessage> SignedMessageAsync(CaseStart start, InboxRef inbox, InboundMessageKind kind)
    {
        DateTimeOffset now = await NowAsync();
        InboundMessage message = TestData.Message(start, inbox, kind, now);
        return message with { Envelope = await Keys.SignAsync(message, now) };
    }

    /// <summary>Polls <c>GetStatus</c> until <paramref name="done"/> holds (real time; server time does not move).</summary>
    public async Task<CaseStatus> WaitForAsync(WorkflowHandle<CaseWorkflow> handle, Func<CaseStatus, bool> done, string what)
    {
        DateTime until = DateTime.UtcNow + PollFor;
        CaseStatus? last = null;
        while (DateTime.UtcNow < until)
        {
            try
            {
                last = await handle.QueryAsync(wf => wf.GetStatus());
                if (done(last)) return last;
            }
            catch (Temporalio.Exceptions.RpcException)
            {
                // The run is between continue-as-new runs or not started yet.
            }
            await Task.Delay(50);
        }
        throw new TimeoutException($"Waiting for {what}; last state {last?.State} (prior {last?.PriorState}, gate {last?.OpenGateKind})");
    }

    /// <summary>Polls until <paramref name="done"/> holds (real time).</summary>
    public static async Task WaitUntilAsync(Func<Task<bool>> done, string what)
    {
        DateTime until = DateTime.UtcNow + PollFor;
        while (DateTime.UtcNow < until)
        {
            if (await done()) return;
            await Task.Delay(50);
        }
        throw new TimeoutException($"Waiting for {what}");
    }

    /// <summary>Waits until the case continued as new (its current run is not the first one).</summary>
    public Task WaitForNewRunAsync(StartedCase c) =>
        WaitUntilAsync(async () => (await c.Handle.DescribeAsync()).RunId != c.FirstRunId, "continue-as-new");

    /// <summary>Waits until <paramref name="activity"/> has been called <paramref name="times"/> times.</summary>
    public Task WaitForCallsAsync(string activity, int times) =>
        WaitUntilAsync(() => Task.FromResult(Scenario.Count(activity) >= times), $"{times} x {activity}");

    /// <summary>The gate's final view (queries work on closed workflows).</summary>
    public Task<GateView> GateAsync(string gateId) => Client.GetWorkflowHandle<HumanGateWorkflow>(gateId).QueryAsync(wf => wf.GetGate());

    public Task<CaseStatus> WaitForStateAsync(WorkflowHandle<CaseWorkflow> handle, CaseStateName state) =>
        WaitForAsync(handle, s => s.State == state, state.ToString());

    /// <summary>Waits until a gate of <paramref name="kind"/> is open and its workflow answers <c>GetGate</c>.</summary>
    public async Task<GateView> WaitForGateAsync(WorkflowHandle<CaseWorkflow> handle, GateKind kind)
    {
        CaseStatus status = await WaitForAsync(handle, s => s.OpenGateKind == kind && s.OpenGateId is not null, $"gate {kind}");
        DateTime until = DateTime.UtcNow + PollFor;
        while (true)
        {
            try
            {
                return await Client.GetWorkflowHandle<HumanGateWorkflow>(status.OpenGateId!).QueryAsync(wf => wf.GetGate());
            }
            catch (Temporalio.Exceptions.RpcException) when (DateTime.UtcNow < until)
            {
                await Task.Delay(50);
            }
        }
    }

    /// <summary>
    /// Submits a decision with a portal token (step-up included) minted at server time. The token's <c>dec</c> claim is
    /// <paramref name="decision"/> unless <paramref name="tokenDecision"/> says otherwise (a forged swap); its <c>opt</c> claim
    /// is <paramref name="option"/> unless <paramref name="tokenOption"/> says otherwise. A step-up gate gets a written reason,
    /// as the portal requires.
    /// </summary>
    public async Task<GateStatus> DecideAsync(GateView gate, string oid, IReadOnlyList<ActorRole> roles, DecisionKind decision,
        string? option = null, decimal? newCapUsd = null, InboxRef? comment = null, string? planSha256 = null, string? updateId = null,
        DecisionKind? tokenDecision = null, string? tokenOption = null)
    {
        DateTimeOffset now = await NowAsync();
        string token = await Keys.TokenAsync(oid, ActorActions.GateDecide, gate.GateId, now, roles, gate.Nonce, decision: tokenDecision ?? decision,
            option: tokenOption ?? option);
        comment ??= gate.RequiresStepUp ? TestData.Inbox($"reason-{oid}", now) : null;
        GateDecisionRequest request = new(gate.GateId, gate.PlanVersion, planSha256 ?? gate.PlanSha256, gate.Nonce, token, decision, option, comment,
            OverlapAcknowledged: true, QuarantineAcknowledged: true, NewCapUsd: newCapUsd);
        return await Client.GetWorkflowHandle<HumanGateWorkflow>(gate.GateId).ExecuteUpdateAsync(wf => wf.SubmitDecisionAsync(request),
            new WorkflowUpdateOptions(updateId ?? IdempotencyKeys.GateDecisionUpdateId(gate.GateId, oid, gate.Nonce)));
    }

    /// <summary>A signed kill-switch pause for every case (global scope).</summary>
    public async Task<PauseCommand> PauseAsync(WorkflowHandle<CaseWorkflow> handle, PauseLevel level)
    {
        DateTimeOffset now = await NowAsync();
        PauseCommand pause = new($"ks-{Guid.NewGuid():N}", level, KillSwitchScope.Global, "change_freeze", now);
        pause = pause with { Envelope = await Keys.SignAsync(pause, now) };
        await handle.SignalAsync(wf => wf.PauseAsync(pause));
        return pause;
    }

    /// <summary>Signed resume assertions bound to the pause command.</summary>
    public async Task<ResumeRequest> ResumeRequestAsync(PauseCommand pause, params (string Oid, ActorRole Role)[] actors)
    {
        DateTimeOffset now = await NowAsync();
        var tokens = new List<string>();
        foreach ((string oid, ActorRole role) in actors) tokens.Add(await Keys.TokenAsync(oid, ActorActions.CaseResume, pause.CommandId, now, [role]));
        return new ResumeRequest(tokens, pause.CommandId);
    }

    /// <summary>A case command token (<c>case.cancel</c>, <c>case.takeover</c>, <c>case.rerun</c>) for this case.</summary>
    public async Task<string> CaseTokenAsync(string caseWorkflowId, string action, string oid, params ActorRole[] roles) =>
        await Keys.TokenAsync(oid, action, caseWorkflowId, await NowAsync(), roles);

    /// <summary>A dispatcher-signed PR webhook hint.</summary>
    public async Task<PrEvent> PrEventAsync(string caseId, PrEventKind kind, long? commentId = null)
    {
        DateTimeOffset now = await NowAsync();
        PrEvent e = new(caseId, $"delivery-{Guid.NewGuid():N}", kind, TestData.Repo, 1488, "c91f3e7", now, commentId, "mchen");
        return e with { Envelope = await Keys.SignAsync(e, now) };
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await Task.WhenAll(_workers);
        _stop.Dispose();
        await Env.ShutdownAsync();
        Scenario.Dispose();
    }
}
