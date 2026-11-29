using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Workflows.Gates;
using Temporalio.Exceptions;
using Temporalio.Workflows;

namespace AutoDev.Workflows.Cases;

public sealed partial class CaseWorkflow
{
    /// <summary>
    /// Opens one gate and waits for it (Sections 4.6 and 11.3). One activity snapshots the gate spec, so later validation
    /// is deterministic. While the gate is open the case forwards thread replies as inbox refs and re-checks base drift
    /// every 24 h; drift withdraws the gate by requesting its cancellation, as do Pause, Cancel, TakeOver and RerunPhase.
    /// </summary>
    private async Task<object> RunGateAsync(GateKind kind)
    {
        int number = _s.Data.Counters.GatesOpened + 1;
        GateSpec spec = GateRules.Complete(await SnapshotGateAsync(kind, number));
        _s = _s.WithGateOpened(spec);
        Workflow.Logger.GateOpened(spec.GateId, kind.ToString());
        // Back from Paused or Parked (Resume, an automatic resume or a Retry): a new gate with a new nonce (finding WF-5).
        if (_s.EnteredFrom.IsOverlay()) Workflow.Logger.GateReopened(spec.GateId, kind.ToString(), _s.EnteredFrom.ToString());

        using var withdraw = CancellationTokenSource.CreateLinkedTokenSource(_phaseCancel.Token);
        ChildWorkflowHandle<HumanGateWorkflow, GateResult> gate = await Workflow.StartChildWorkflowAsync(
            (HumanGateWorkflow wf) => wf.RunAsync(spec), GateOptions(spec.GateId, withdraw.Token));
        Task<GateResult> result = gate.GetResultAsync();
        try
        {
            while (!result.IsCompleted)
            {
                using var wake = CancellationTokenSource.CreateLinkedTokenSource(Workflow.CancellationToken);
                Task tick = Workflow.DelayAsync(CaseLimits.DriftCheckEvery, wake.Token);
                Task reply = Workflow.WaitConditionAsync(() => _s.HasPendingMessage || _s.InterruptRequested, wake.Token);
                Task first = await Workflow.WhenAnyAsync(result, tick, reply);
                wake.Cancel();                                              // drop the timer or the wait that did not fire
                if (first == result) break;
                if (_s.InterruptRequested)
                {
                    withdraw.Cancel();
                    break;
                }
                if (first == reply)
                {
                    InboxRef answer = _s.NextPendingMessage.InboxRef;
                    // A ref, never text: IntakeWorkflow a{n+1} runs RedactAndScan and content-safety-screen on it. When the
                    // gate closed meanwhile the message stays pending and the case takes the gate's result (finding WF-6).
                    if (kind == GateKind.Clarification && !await GateAnswers.TryForwardAsync(gate, answer)) break;
                    _s = _s.WithMessageConsumed(answer.InboxId);            // outside a Clarification gate it stays as thread context
                }
                else if (first == tick && kind.WatchesBaseDrift())         // plan, scope, budget, escalation
                {
                    DriftResult drift = await CheckBaseDriftAsync();
                    if (drift.Drifted && drift.ChangedScopedPaths.Count > 0)
                    {
                        // A workflow cannot send an Update to another workflow, so the parent withdraws the gate by requesting
                        // cancellation. The gate marks itself Withdrawn, updates its card and returns normally.
                        _s = _s.WithGateWithdrawnForDrift(drift);
                        withdraw.Cancel();
                        break;
                    }
                }
            }
        }
        finally
        {
            // A fault or cancellation escaping while the gate is open (a failed drift check, say) must not leave the gate
            // running behind a parked case: withdraw it and wait until it closed (finding WF-5).
            if (!result.IsCompleted)
            {
                withdraw.Cancel();
                try
                {
                    await result;
                }
                catch (Exception e) when (e is TemporalException)
                {
                    Workflow.Logger.ReleaseFailed("gate", e.GetType().Name);
                }
            }
        }
        GateResult closed = await result;
        if (_s.InterruptRequested) return new PhaseInterrupted(_s.Interrupt);
        return await CloseGateAsync(kind, number, spec, closed);
    }

    private async Task<GateSpec> SnapshotGateAsync(GateKind kind, int number)
    {
        ArtifactRef? subject = _s.GateSubject(kind);
        RiskDecision? risk = null;
        string? planSha256 = null;
        ArtifactRef? overlap = null;
        BudgetRequestInfo? budget = null;
        switch (kind)
        {
            case GateKind.Escalation:
                EscalationPackageRequest package = _s.EscalationPackage(number);
                subject = await Workflow.ExecuteActivityAsync((IArtifactActivities a) => a.BuildEscalationPackageAsync(package), ActivityOptionsCatalog.ArtifactIo);
                break;
            case GateKind.PlanApproval when _s.RepoId() is not null:
                // Open cases, open PRs, soft path claims and the same Jira link: a banner the approver must acknowledge.
                OverlapRequest overlapRequest = _s.OverlapRequest(number);
                OverlapReport report = await Workflow.ExecuteActivityAsync((IWorkContextActivities a) => a.FindOverlappingWorkAsync(overlapRequest),
                    ActivityOptionsCatalog.Integrations);
                // TODO(spec §4.4): re-run duplicate-judge on report.CandidatesRef and route a likely duplicate back to the requester.
                overlap = report.HasOverlap ? report.ReportRef : null;
                break;
            case GateKind.ScopeChange:
                // The delta at the tier recomputed over the approved scope plus the requested paths (Section 8.4).
                RiskPolicyRequest riskRequest = _s.ScopeDeltaRisk(number);
                risk = await Workflow.ExecuteActivityAsync((IPolicyActivities a) => a.EvaluateRiskPolicyAsync(riskRequest), ActivityOptionsCatalog.Integrations);
                RenderProposalRequest render = _s.ScopeDeltaProposal(number, risk);
                ProposalRendering delta = await Workflow.ExecuteActivityAsync((IChatActivities a) => a.RenderProposalAsync(render), ActivityOptionsCatalog.ArtifactIo);
                (subject, planSha256) = (delta.ProposalRef, delta.PlanSha256);
                break;
            case GateKind.BudgetExtension:
                CaseBudgetRequest budgetRequest = new(_s.Tenant, _s.CaseId);
                CaseBudget ledger = await Workflow.ExecuteActivityAsync((IControlActivities a) => a.GetCaseBudgetAsync(budgetRequest), ActivityOptionsCatalog.Integrations);
                BudgetRequestInfo pending = _s.Data.PendingBudget ?? new BudgetRequestInfo(ledger.SpentUsd, 0, ledger.TierCapUsd / 2, ledger.TierCapUsd, ledger.CapUsd);
                budget = pending with { SpentUsd = ledger.SpentUsd, TierCapUsd = ledger.TierCapUsd, CurrentCapUsd = ledger.CapUsd };
                break;
        }
        GateSpecRequest request = _s.GateRequest(kind, number, Workflow.NewGuid().ToString("N"), Workflow.UtcNow, subject, risk, planSha256, overlap, budget);
        return await Workflow.ExecuteActivityAsync((IPolicyActivities a) => a.SnapshotGateSpecAsync(request), ActivityOptionsCatalog.Integrations);
    }

    /// <summary>Records the WORM decision, ingests the decisive comment and reads the approved option's scope.</summary>
    private async Task<GateOutcome> CloseGateAsync(GateKind kind, int number, GateSpec spec, GateResult closed)
    {
        ArtifactRef? decisionRef = null;
        if (closed.Decisions.Count > 0)
        {
            GateDecisionRecord record = CaseState.DecisionRecord(_s.GateScope(number), spec, closed);
            decisionRef = await Workflow.ExecuteActivityAsync((IArtifactActivities a) => a.WriteGateDecisionAsync(record), ActivityOptionsCatalog.ArtifactIo);
        }
        GateDecision? decisive = closed.Decisive();
        ArtifactRef? comment = null;
        if (decisive?.CommentRef is { } inbox && decisive.Decision is not DecisionKind.Answer)
        {
            // A comment or reason passes IngestHumanText before it becomes an artifact; the next phase screens it.
            IngestHumanTextRequest ingest = new(_s.GateScope(number), inbox, HumanTextKind.GateComment);
            RedactionResult redacted = await Workflow.ExecuteActivityAsync((IIngestActivities a) => a.IngestHumanTextAsync(ingest), ActivityOptionsCatalog.Redaction);
            comment = redacted.RedactedRef;
        }
        ArtifactFacts? optionFacts = null;
        if (kind == GateKind.PlanApproval && closed.Status == GateStatus.Approved && decisive?.Option is { } option
            && option != _s.Data.RecommendedOptionId && _s.Data.LatestArtifacts.TryGetValue(ArtifactTypes.PlanOptions, out ArtifactRef? options))
        {
            ArtifactFactsRequest factsRequest = new(options, option, _s.Data.Repo);
            optionFacts = await Workflow.ExecuteActivityAsync((IArtifactFactsActivities a) => a.ReadArtifactFactsAsync(factsRequest), ActivityOptionsCatalog.ArtifactIo);
        }
        DriftResult? drift = _s.GateDrift;
        return new GateOutcome(kind, spec.GateId, closed, spec)
        {
            WithdrawnForDrift = drift is not null,
            DriftPin = drift is null ? null : drift.NewPin ?? (_s.Data.Repo is { } pin ? pin with { BaseSha = drift.CurrentHeadSha, PinnedAt = Workflow.UtcNow } : null),
            CommentRef = comment,
            OptionFacts = optionFacts,
            DecisionRef = decisionRef,
        };
    }

    private static ChildWorkflowOptions GateOptions(string gateId, CancellationToken withdraw) => new()
    {
        Id = gateId,
        TaskQueue = TaskQueues.Orchestration,
        ParentClosePolicy = ParentClosePolicy.RequestCancel,
        CancellationToken = withdraw,
    };
}
