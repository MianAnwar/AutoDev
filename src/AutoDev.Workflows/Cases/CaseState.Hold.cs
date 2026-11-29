using AutoDev.Contracts.Phases;

namespace AutoDev.Workflows.Cases;

public sealed partial record CaseState
{
    /// <summary>
    /// True when <paramref name="outcome"/> must not move the case (review findings WF-1 and WF-4): the case is Paused or
    /// Parked, or a Cancel or TakeOver is pending. A child or activity can still return after the case asked it to stop.
    /// Interrupts, re-runs and the start check are how the case leaves those states, so they are always applied.
    /// </summary>
    public bool HoldsOutcome(object outcome) => (OnHold || TerminalRequest is not null)
        && outcome is not (PhaseInterrupted or RerunRequested or SecurityRejected);

    /// <summary>
    /// Keeps what a held result already did (its spend and artifacts, a posted card, an opened PR) without its forward
    /// transition, then applies the pending interrupt. Paused stays Paused, a fault does not turn it into Parked, and the
    /// phase re-runs from its inputs on Resume. A pending Cancel or TakeOver closes the case, and a PR the result opened is
    /// recorded first, so the close comments on it and labels it (Section 10.5).
    /// </summary>
    private CaseState Hold(object outcome, DateTimeOffset now)
    {
        CaseState kept = outcome switch
        {
            CaseCardPosted { Card: { } card } => WithCaseCard(card),
            IntakeOutcome o => Spend(o.SpentUsd).Remember(o.BriefRef, o.QuestionsRef, o.RoutingRef, o.DuplicateVerdictRef, o.SafetyFlagsRef, o.QuarantineRef),
            InvestigationOutcome o => Spend(o.SpentUsd).Remember(o.RepoMapRef, o.ReportRef, o.ValidationRef, o.ReproPatchRef, o.ReproResultRef, o.DiagnosisRef),
            PlanningOutcome o => Spend(o.SpentUsd).Remember(o.ProposalRef, o.OptionsRef, o.CritiqueRef, o.Risk?.Ref),
            ImplOutcome o => Spend(o.SpentUsd).Remember(o.ChangesetRef, o.ResultRef),
            VerifyOutcome o => Spend(o.SpentUsd).Remember(o.ReportRef, o.FindingsRef),
            PrPublication o => Spend(o.SpentUsd).Remember(o.PublicationRef, o.NarrativeRef).WithPublishedPr(o),
            GateOutcome g => Remember(g.DecisionRef),
            CiTriaged ci => Remember(ci.TriageRef, ci.SummaryRef),
            _ => this,
        };
        InterruptReason reason = Interrupt == InterruptReason.None ? InterruptReason.Pause : Interrupt;
        return (kept with { GateDrift = null }).OnInterrupted(new PhaseInterrupted(reason), now);
    }

    /// <summary>
    /// The PR a held publication opened or updated. <c>PrOpenedAt</c> stays unset, so the publication that later moves the
    /// case to InReview still posts the PR-opened notices.
    /// </summary>
    private CaseState WithPublishedPr(PrPublication o) =>
        o.Pr is { } pr && o.Kind is PublishOutcomeKind.Opened or PublishOutcomeKind.Updated
            ? Set(d => d with { Pr = pr, PrHeadSha = o.HeadSha ?? d.PrHeadSha, HasSoftClaim = true })
            : this;
}
