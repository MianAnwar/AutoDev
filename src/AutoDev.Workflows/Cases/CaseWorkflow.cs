using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Audit;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using Temporalio.Exceptions;
using Temporalio.Workflows;

namespace AutoDev.Workflows.Cases;

/// <summary>
/// One case per chat thread, <c>case/{caseId}</c> (spec Sections 4.1 to 4.4 and 11.3): owns the state machine, every
/// human wait, the phase ledger and every case-level chat, Jira and PR-comment write. The pure <see cref="CaseState"/>
/// makes every transition; this class only runs children, gates and activities and feeds their results back.
/// AutoUpgrade with the patch life cycle; continues as new only at a quiescent boundary.
/// </summary>
[Workflow(VersioningBehavior = Temporalio.Common.VersioningBehavior.AutoUpgrade)]
public sealed partial class CaseWorkflow
{
    private readonly List<ISignedMessage> _unverified = [];                // signed messages that arrived before the keys loaded
    private CaseState _s;
    private CancellationTokenSource _phaseCancel = new();                   // cancels the running phase child or gate at a safe point
    private CancellationTokenSource? _leaseRenewal;
    private CaseStateName _recorded;
    private readonly bool _snapshotRefused;                                 // a fresh run carried a CaseStart.Snapshot (SEC-1)

    /// <summary>
    /// Update-with-start runs the <c>RegisterMessage</c> handler before the run method, and after continue-as-new a signal
    /// can be handled before it too. State is therefore built here, from exactly the run method's parameter.
    /// </summary>
    [WorkflowInit]
    public CaseWorkflow(CaseStart start)
    {
        // The snapshot is honoured only after continue-as-new; whoever starts the workflow writes CaseStart (finding SEC-1).
        bool continued = Workflow.Info.ContinuedRunId is not null;
        _s = CaseState.From(start, continued);
        _recorded = _s.Name;
        _snapshotRefused = start.Snapshot is not null && !continued;
        if (_snapshotRefused) Workflow.Logger.SnapshotRefused(_s.CaseId);
    }

    /// <summary>Metadata for the portal and the dispatcher.</summary>
    [WorkflowQuery(WorkflowMessages.Case.GetStatus)]
    public CaseStatus GetStatus() => _s.ToStatus();

    /// <summary>Runs the case to a terminal state.</summary>
    [WorkflowRun]
    public async Task<CaseOutcome> RunAsync(CaseStart start)
    {
        // _s already holds this start (see the constructor); it is not rebuilt here.
        if (_snapshotRefused) await LedgerSecurityEventAsync("security.snapshot_refused");
        await StartUpAsync();
        while (!_s.IsTerminal)
        {
            await SettleAsync();
            if (_s.IsTerminal) break;
            if (await HandlePendingAsync()) continue;
            if (_s.OnHold)                                                  // Paused or Parked overlay (Section 4.3)
            {
                await ReleaseLeaseAndSandboxAsync();                        // Section 10.2: nothing is held across a wait
                await HoldAsync();
                continue;
            }
            if (!_s.Name.UsesLease()) await ReleaseLeaseAndSandboxAsync();  // for example after a drift re-plan (no-op if nothing is held)
            if (_s.Lease is not null && _s.Name.RenewsLease()) StartLeaseRenewal();

            _phaseCancel.Dispose();
            _phaseCancel = CancellationTokenSource.CreateLinkedTokenSource(Workflow.CancellationToken);
            object outcome;
            try
            {
                outcome = await StepAsync();
            }
            catch (Exception e) when (TemporalException.IsCanceledException(e) && _s.InterruptRequested)
            {
                outcome = new PhaseInterrupted(_s.Interrupt);               // Pause, LeaseLost, RerunPhase, Cancel: re-run from inputs later
            }
            catch (Exception e) when (e is ChildWorkflowFailureException or ActivityFailureException && !TemporalException.IsCanceledException(e))
            {
                outcome = InfrastructureFault.From(e);                      // error type only, never the message; parks (Section 10.5)
            }
            // Read _s only after the await: handlers (messages, hints, Pause, lease grants) may have replaced it meanwhile.
            // A result that lands while Paused, or with a Cancel pending, is held, never applied forward (findings WF-1, WF-4).
            if (_s.HoldsOutcome(outcome)) Workflow.Logger.OutcomeHeld(_s.CaseId, outcome.GetType().Name, _s.Name.ToString());
            _s = _s.Apply(outcome, Workflow.UtcNow);

            // Only a granted AwaitingRepoLease, Implementing, Verifying, Publishing and Revising hold a lease or a sandbox.
            if (_s.OnHold || !_s.Name.UsesLease()) await ReleaseLeaseAndSandboxAsync();
            await SettleAsync();

            // Continue-as-new only at a quiescent boundary: on entering InReview, or when the server suggests it.
            bool boundary = _s.JustEntered(CaseStateName.InReview) || Workflow.ContinueAsNewSuggested;
            if (boundary && _s.AtQuiescentBoundary && _leaseRenewal is null && _unverified.Count == 0 && Workflow.AllHandlersFinished)
            {
                Workflow.Logger.ContinuedAsNew(_s.CaseId, _s.Name.ToString());
                CaseStart next = _s.Start with { Snapshot = _s.ToSnapshot() };   // built outside the lambda (CS8849)
                throw Workflow.CreateContinueAsNewException((CaseWorkflow wf) => wf.RunAsync(next));
            }
        }
        await ReleaseLeaseAndSandboxAsync();
        await SettleAsync();
        return _s.Outcome;
    }

    /// <summary>The next step of the current state: a pending drift check, the budget and control checks, then the state's work.</summary>
    private async Task<object> StepAsync()
    {
        if (_s.Data.NeedsDriftCheck) return await CheckBaseDriftAsync();
        if (_s.ProjectedOverCap() is { } overCap) return overCap;
        if (_s.Name == CaseStateName.Implementing && await PreImplementCheckAsync() is { } blocked) return blocked;
        return _s.Name switch
        {
            CaseStateName.Received => await PostCaseCardAsync(),
            CaseStateName.Triaging => await IntakeAsync(),
            CaseStateName.AwaitingClarification => await RunGateAsync(GateKind.Clarification),
            CaseStateName.AwaitingDuplicateConfirmation => await RunGateAsync(GateKind.DuplicateConfirmation),
            CaseStateName.Investigating => await InvestigateAsync(_s.PhaseInput(PhaseKind.Investigate)),
            CaseStateName.Planning => await PlanAsync(_s.PhaseInput(PhaseKind.Plan)),
            CaseStateName.AwaitingApproval => await RunGateAsync(GateKind.PlanApproval),
            CaseStateName.Implementing => await ImplementAsync(_s.PhaseInput(PhaseKind.Implement)),
            CaseStateName.Verifying => await VerifyAsync(_s.PhaseInput(PhaseKind.Verify)),
            CaseStateName.AwaitingScopeApproval => await RunGateAsync(GateKind.ScopeChange),
            CaseStateName.AwaitingBudgetApproval => await RunGateAsync(GateKind.BudgetExtension),
            CaseStateName.Publishing => await PublishAsync(_s.PhaseInput(PhaseKind.Publish)),
            CaseStateName.Revising => await RunRevisionAsync(),
            CaseStateName.Escalated => await RunGateAsync(GateKind.Escalation),
            CaseStateName.AwaitingRepoLease => await WaitForLeaseAsync(),
            CaseStateName.InReview => await WaitForReviewAsync(),
            // An unknown state fails the workflow task, so the case stalls with an alert instead of closing.
            _ => throw new InvalidOperationException($"No handler for state {_s.Name}"),
        };
    }

    /// <summary>
    /// Loads the trusted keys (never from <c>CaseStart</c>, which the dispatcher writes) and the config snapshot, then
    /// verifies every signed message that arrived before the keys, including the first <c>RegisterMessage</c>.
    /// </summary>
    private async Task StartUpAsync()
    {
        while (!_s.KeysLoaded || _s.Data.ConfigSnapshot is null)
        {
            try
            {
                if (!_s.KeysLoaded)
                {
                    TrustedKeysRequest keysRequest = new(_s.Tenant);
                    TrustedKeys keys = await Workflow.ExecuteActivityAsync((IControlActivities a) => a.GetTrustedKeysAsync(keysRequest), ActivityOptionsCatalog.Integrations);
                    _s = _s.WithTrustedKeys(keys);
                }
                if (_s.Data.ConfigSnapshot is null) _s = _s.WithControl(await GetControlStateAsync());
            }
            catch (ActivityFailureException e) when (!TemporalException.IsCanceledException(e))
            {
                // Without keys nothing can be verified: wait and retry rather than act on unverified input.
                Workflow.Logger.NotificationDebt("startup", FailureClassifierType(e));
                await Workflow.DelayAsync(TimeSpan.FromMinutes(5));
            }
        }
        Workflow.UpsertTypedSearchAttributes(AutoDevSearchAttributes.CaseId.ValueSet(_s.CaseId), AutoDevSearchAttributes.Tenant.ValueSet(_s.Tenant),
            AutoDevSearchAttributes.State.ValueSet(_s.Name.ToString()), AutoDevSearchAttributes.StateEnteredAt.ValueSet(_s.Data.StateEnteredAt));
        if (_s.Name == CaseStateName.Received) Workflow.Logger.CaseStarted(_s.CaseId);
        VerifyBuffered();
        await AwaitVerifiedStartAsync();
    }

    /// <summary>
    /// A case leaves Received only after its start <c>RegisterMessage</c> verified, buffered or live: without one, nothing
    /// vouches for the <c>CaseStart</c> (review finding SEC-1). It waits a bounded time, then rejects the case silently.
    /// </summary>
    private async Task AwaitVerifiedStartAsync()
    {
        if (_s.Data.StartVerified || _s.IsTerminal) return;
        await Workflow.WaitConditionAsync(() => _s.Data.StartVerified || _s.IsTerminal, CaseLimits.StartVerificationWait);
        if (_s.Data.StartVerified || _s.IsTerminal) return;
        Workflow.Logger.StartUnverified(_s.CaseId);
        _s = _s.Apply(new SecurityRejected("no_verified_start"), Workflow.UtcNow);
    }

    /// <summary>A security event in the ledger (best effort: an outage records notification debt, never a park).</summary>
    private Task LedgerSecurityEventAsync(string action)
    {
        LedgerEventInput ledger = new(_s.Tenant, _s.CaseId, $"{action}:{_s.CaseId}", ActorKind.System, "autodev-orchestrator", action, _s.WorkflowId,
            null, null, null, null, Workflow.UtcNow);
        return BestEffortAsync("AppendLedgerEvent", Workflow.ExecuteActivityAsync((ILedgerActivities a) => a.AppendLedgerEventAsync(ledger), ActivityOptionsCatalog.ArtifactIo));
    }

    private void VerifyBuffered()
    {
        List<ISignedMessage> buffered = [.. _unverified];
        _unverified.Clear();
        foreach (ISignedMessage message in buffered)
        {
            switch (message)
            {
                // The message that started the case is its root whatever its kind: a reply in a thread with no case yet
                // starts one like a first message. Its envelope is what vouches for the dispatcher-written CaseStart.
                case InboundMessage inbound when !Verified(inbound):
                    if (_s.Name == CaseStateName.Received && _s.IsStartMessage(inbound))
                        _s = _s.Apply(new SecurityRejected("unverified_first_message"), Workflow.UtcNow);
                    break;
                case InboundMessage inbound:
                    _s = _s.WithVerifiedMessage(inbound);           // queues nothing for the start message, which Intake already reads
                    break;
                case PrEvent pr:
                    _ = PrEventAsync(pr);
                    break;
                case CiEvent ci:
                    _ = CiEventAsync(ci);
                    break;
                case RepoLease lease:
                    _ = RepoLeaseGrantedAsync(lease);
                    break;
                case LeaseLost lost:
                    _ = LeaseLostAsync(lost);
                    break;
                case PauseCommand pause:
                    _ = PauseAsync(pause);
                    break;
            }
        }
    }

    private Task<ControlState> GetControlStateAsync(bool cancellable = false)
    {
        ControlStateRequest request = new(_s.Tenant, _s.RepoId(), _s.Start.Channel.Channel);
        ActivityOptions options = cancellable ? Cancellable(ActivityOptionsCatalog.Integrations) : ActivityOptionsCatalog.Integrations;
        return Workflow.ExecuteActivityAsync((IControlActivities a) => a.GetControlStateAsync(request), options);
    }

    /// <summary>
    /// <paramref name="options"/> cancelled with the running step: Pause, LeaseLost, RerunPhase, Cancel and TakeOver stop the
    /// activities a step runs directly, as they stop its child workflow (finding WF-1).
    /// </summary>
    private ActivityOptions Cancellable(ActivityOptions options)
    {
        var copy = (ActivityOptions)options.Clone();
        copy.CancellationToken = _phaseCancel.Token;
        return copy;
    }

    private static string FailureClassifierType(Exception e) => Contracts.Temporal.FailureClassifier.RootErrorType(e);
}
