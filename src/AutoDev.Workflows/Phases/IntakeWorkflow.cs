using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Phases;
using Temporalio.Workflows;

namespace AutoDev.Workflows.Phases;

/// <summary>
/// Intake and triage (spec Sections 2.3 rows 5 to 10, 4.2 and 12.2 S1-05 to S1-08): every inbound human text passes
/// <c>StoreRawMessage</c>, <c>RedactAndScan</c> and <c>content-safety-screen</c>, then <c>intake-triage</c>,
/// <c>EvaluateRoutingPolicy</c> and, when candidates in the routed repo score at least 0.3, <c>duplicate-judge</c>. The
/// messages arrive as inbox refs (<see cref="PhaseParameters.InboxRefs"/>: the first message, then the clarification
/// answers). Pinned; no external side effects.
/// </summary>
[Workflow(VersioningBehavior = Temporalio.Common.VersioningBehavior.Pinned)]
public sealed class IntakeWorkflow
{
    /// <summary>
    /// The <see cref="IntakeOutcome.OutOfScopeReason"/> when the screen withheld every message (refused, failed or no
    /// screened text): nothing reaches triage, and the case belongs to the triage owner (Section 2.3 row 6). IntakeOutcome
    /// has no escalation variant, so the case maps this reason to Escalated, not OutOfScope.
    /// </summary>
    public const string ScreenWithheldReason = "content_screen_withheld";

    /// <summary>Runs one intake attempt (<c>case/{caseId}/intake/a{n}</c>).</summary>
    [WorkflowRun]
    public async Task<IntakeOutcome> RunAsync(PhaseInput input)
    {
        var run = new PhaseRun(input);
        IntakeOutcome outcome;
        try
        {
            outcome = await TriageAsync(run);
        }
        catch (Exception e) when (run.IsDeadline(e))
        {
            outcome = IntakeOutcome.Incomplete(run.Produced);
        }
        await run.WriteManifestAsync(outcome.Kind.ToString());
        return outcome with { SpentUsd = run.SpentUsd };
    }

    private static async Task<IntakeOutcome> TriageAsync(PhaseRun run)
    {
        PhaseParameters p = run.Params;
        ChannelRef channel = p.Channel ?? throw new InvalidOperationException("Intake needs the requester channel");
        var redacted = new List<ArtifactRef>();
        bool phi = false, secret = false, suspected = false;
        foreach (InboxRef inbox in p.InboxRefs)
        {
            // The raw body becomes chat.raw_event in restricted storage; models only ever see the redacted text.
            StoreRawMessageRequest store = new(run.Scope, inbox);
            ArtifactRef raw = await Workflow.ExecuteActivityAsync((IIngestActivities a) => a.StoreRawMessageAsync(store),
                run.Within(ActivityOptionsCatalog.ArtifactIo));
            run.Keep(raw);
            HumanTextKind kind = redacted.Count == 0 ? HumanTextKind.FirstMessage : HumanTextKind.ClarificationAnswer;
            RedactionRequest request = new(run.Scope, raw, kind);
            RedactionResult result = await Workflow.ExecuteActivityAsync((IIngestActivities a) => a.RedactAndScanAsync(request),
                run.Within(ActivityOptionsCatalog.Redaction));
            run.Keep(result.RedactedRef, result.ReportRef, result.RestrictedBlockRef);
            redacted.Add(result.RedactedRef);
            phi |= result.PhiFound;
            secret |= result.SecretFound;
            suspected |= result.InjectionSuspected;
        }

        // Screen the redacted text. Only the screened text (quarantined substrings removed by exact match) reaches a model;
        // a refused or failed screen withholds the whole message and flags the case (fails closed).
        ScreenVerdict screen = await run.ScreenAsync(redacted, suspected);
        ArtifactRef? flags = screen.FlagsRef;
        IntakeOutcome screened = new()
        {
            Kind = IntakeOutcomeKind.Ready,
            SafetyFlagsRef = flags,
            QuarantineRef = screen.QuarantineRef,
            InjectionFlagged = screen.Flagged,
            PhiFound = phi,
            SecretFound = secret,
        };
        if (screen.Withheld) return screened with { Kind = IntakeOutcomeKind.OutOfScope, OutOfScopeReason = ScreenWithheldReason };

        LlmStepResult triage = await run.StepAsync(LlmStepIds.IntakeTriage, screen.ModelInputs);
        if (triage.Status == LlmStepStatus.Refused) return screened with { Kind = IntakeOutcomeKind.OutOfScope, OutOfScopeReason = "triage_refused" };
        ArtifactRef? questions = PhaseRun.Output(triage, ArtifactTypes.IntakeQuestions);
        ArtifactRef? brief = PhaseRun.Output(triage, ArtifactTypes.IntakeCaseBrief);
        if (questions is not null || brief is null)
            return screened with { Kind = IntakeOutcomeKind.NeedsClarification, QuestionsRef = questions, BriefRef = brief };

        ArtifactFacts facts = await run.FactsAsync(brief);

        // Routing (row 9): deny by default, deterministic for the brief and the policy version. An out-of-scope request
        // needs no duplicate check; the case closes it with the policy's reason.
        RoutingPolicyRequest routingRequest = new(run.Scope, brief, channel, flags, p.Synthetic);
        RoutingDecision routing = await Workflow.ExecuteActivityAsync((IPolicyActivities a) => a.EvaluateRoutingPolicyAsync(routingRequest),
            run.Within(ActivityOptionsCatalog.Integrations));
        run.Keep(routing.Ref);
        IntakeOutcome ready = screened with
        {
            CaseKind = ParseKind(facts.Get(FactKeys.Kind)),
            BriefRef = brief,
            Routing = routing,
            RoutingRef = routing.Ref,
            SecuritySensitive = routing.SecuritySensitive,
        };
        if (!routing.InScope) return ready;

        // Duplicates: candidates retrieved by code in the routed repo; the judge runs only when one scores at least 0.3 (row 8).
        DuplicateSearchRequest search = new(run.Scope, brief, routing.Repo);
        DuplicateCandidates candidates = await Workflow.ExecuteActivityAsync((IWorkContextActivities a) => a.SearchDuplicateCandidatesAsync(search),
            run.Within(ActivityOptionsCatalog.Integrations));
        run.Keep(candidates.CandidatesRef);
        if (!candidates.WorthJudging() || candidates.CandidatesRef is null) return ready;
        LlmStepResult judge = await run.StepAsync(LlmStepIds.DuplicateJudge, [brief, candidates.CandidatesRef]);
        if (PhaseRun.Output(judge, ArtifactTypes.IntakeDuplicateVerdict) is not { } verdict) return ready;
        ArtifactFacts verdictFacts = await run.FactsAsync(verdict);
        string? duplicateOf = verdictFacts.Get(FactKeys.DuplicateOf);
        return duplicateOf is null
            ? ready with { DuplicateVerdictRef = verdict }
            : ready with
            {
                Kind = IntakeOutcomeKind.Duplicate,
                DuplicateVerdictRef = verdict,
                DuplicateOf = duplicateOf,
                DuplicateConfidence = verdictFacts.Number(FactKeys.Confidence),
            };
    }

    private static CaseKind ParseKind(string? kind) => kind?.ToLowerInvariant() switch
    {
        "bug" => CaseKind.Bug,
        "feature" => CaseKind.Feature,
        "question" => CaseKind.Question,
        _ => CaseKind.Other,
    };
}
