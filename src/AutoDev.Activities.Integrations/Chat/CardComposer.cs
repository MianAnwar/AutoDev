using System.Globalization;
using System.Text.RegularExpressions;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;

namespace AutoDev.Activities.Integrations.Chat;

/// <summary>
/// Builds every AutoDev card from templates and allowlisted fields (spec Sections 6.4, 6.5, 8.4 and 8.6): operational
/// tone, no emoji, signed "AutoDev (AI)" with the case ID and the audit-trail link. Free text never travels in requests;
/// the only model-derived text is the brief summary and plan titles, which the renderers escape.
/// </summary>
public sealed partial class CardComposer(CardLinks links)
{
    /// <summary>The signature every message carries.</summary>
    public static string Footer(string caseId) => $"AutoDev (AI) | Case {caseId} | AI-generated.";

    /// <summary>The case card (edited in place).</summary>
    public ChatCard CaseCard(CaseCard card, BriefFields? brief)
    {
        if (card.SecuritySensitive || card.CardType == CardTypes.RoutedToSecurity)
            return new ChatCard("Routed to Security.", [], [], [], [links.Case(card.CaseId)], Footer(card.CaseId));
        if (card.CardType == CardTypes.ShadowAck)
            return new ChatCard("Logged for AutoDev evaluation; a human will handle this request.", [], [], [], [], Footer(card.CaseId));

        var lines = new List<string>();
        if (brief?.Summary is { Length: > 0 } summary) lines.Add(DropSentencesWithPhiTokens(summary));
        var facts = new List<CardFact>();
        if (brief?.Kind is { } kind) facts.Add(new("Kind", kind));
        if (brief?.Severity is { } severity) facts.Add(new("Severity", severity));
        if (brief?.Component is { } component) facts.Add(new("Component", component));
        if (card.Tier is { } tier) facts.Add(new("Risk", tier.ToString()));
        if (card.JiraKey is { } jira) facts.Add(new("Jira", jira));
        if (card.Pr is { } pr) facts.Add(new("Pull request", $"{pr.Repo.FullName()} #{pr.Number}"));
        if (card.SpentUsd > 0) facts.Add(new("Spend so far", Usd(card.SpentUsd)));
        return new ChatCard(StateText(card.State, card.Mode, card.ParkReason), lines, facts, [], [links.Case(card.CaseId)], Footer(card.CaseId));
    }

    /// <summary>A templated thread message (Section 4.4 actions).</summary>
    public ChatCard ThreadMessage(ThreadMessageRequest request)
    {
        string pr = request.Pr is { } p ? $"PR #{p.Number} on {p.Repo.FullName()}" : "the draft PR";
        string reason = request.ReasonCode is { Length: > 0 } code ? $" ({code})" : "";
        string text = request.Kind switch
        {
            ThreadMessageKind.OutOfScope => $"This request is out of scope for AutoDev{reason}. Case closed.",
            ThreadMessageKind.Duplicate => "This request duplicates existing work. Case closed; follow the linked case.",
            ThreadMessageKind.StaleClosing => "No reply arrived before the deadline, so the case is closing as stale.",
            ThreadMessageKind.ShadowOutput => "Shadow run finished; its output is in the AutoDev shadow channel.",
            ThreadMessageKind.ProposalOnly => "Proposal only: a human implements this change from the approved plan.",
            ThreadMessageKind.Rejected => "The plan was rejected. Reason recorded. Case closed.",
            ThreadMessageKind.PrOpened => $"Draft {pr} opened from the AutoDev fork. AutoDev does not merge; a human marks the PR ready and merges.",
            ThreadMessageKind.PrNudge => $"Draft {pr} is waiting for review.",
            ThreadMessageKind.StalePr => $"Draft {pr} has had no activity for 30 days.",
            ThreadMessageKind.CiRerunRequested => $"CI on {pr} failed in a way that looks flaky. The case owner was asked to re-run it once.",
            ThreadMessageKind.CiRerunOverdue => $"No new CI run arrived on {pr} within 4 business hours; the case owner was notified.",
            ThreadMessageKind.RevisionAbandoned => $"The revision request on {pr} could not be completed{reason}; the case owner was notified.",
            ThreadMessageKind.Escalated => $"Escalated to the case owner{reason}.",
            ThreadMessageKind.Parked => $"Parked{reason}. The platform team has been notified; no work is lost.",
            ThreadMessageKind.Paused => "Paused by a kill switch or an operator. Work resumes after the pause is lifted.",
            ThreadMessageKind.Resumed => "Resumed.",
            ThreadMessageKind.Cancelled => "Cancelled. Case closed.",
            ThreadMessageKind.HandedOff => "Handed off to a human. AutoDev has stopped work on this case.",
            ThreadMessageKind.Abandoned => $"Abandoned{reason}. Case closed.",
            ThreadMessageKind.Completed => $"Completed: {pr} was merged.",
            ThreadMessageKind.ClosedUnmerged => $"Closed: {pr} was closed without merging.",
            _ => throw new ArgumentOutOfRangeException(nameof(request), request.Kind, null),
        };
        return new ChatCard(text, [], [], [], [links.Case(request.CaseId)], Footer(request.CaseId));
    }

    /// <summary>The open gate card with its decision buttons (none when the gate is portal-only).</summary>
    public ChatCard GateCard(GateSpec spec, ProposalSummary? proposal, IReadOnlyList<string> questions)
    {
        var lines = new List<string>();
        var facts = new List<CardFact>();
        switch (spec.Kind)
        {
            case GateKind.Clarification:
                lines.AddRange(questions.Select((q, i) => $"{i + 1}. {q}"));
                lines.Add("Reply in this thread and mention @AutoDev.");
                break;
            case GateKind.BudgetExtension when spec.Budget is { } budget:
                facts.Add(new("Spend so far", Usd(budget.SpentUsd)));
                facts.Add(new("Next step estimate", Usd(budget.NextStepEstimateUsd)));
                facts.Add(new("Requested increment", Usd(budget.RequestedIncrementUsd)));
                facts.Add(new("Current cap", Usd(budget.CurrentCapUsd)));
                break;
        }
        if (proposal is not null)
        {
            foreach (ProposalOption option in proposal.Options)
            {
                string recommended = option.Id == proposal.Recommended ? " (recommended)" : "";
                lines.Add($"Option {option.Id}{recommended}: {option.Title}. {option.ScopePaths.Count} files in scope, about {option.EstimatedLines} lines, {option.TestCount} tests."
                    + (option.NewDependencies.Count > 0 ? $" New dependencies: {string.Join(", ", option.NewDependencies)}." : ""));
            }
            if (proposal.BlockingFindings.Count > 0) lines.Add($"Critique: blocking findings {string.Join(", ", proposal.BlockingFindings)}.");
            facts.Add(new("Estimated cost", Usd(proposal.EstimateUsd)));
        }
        if (spec.ScopePaths.Count > 0) facts.Add(new("Files in scope", string.Join(", ", spec.ScopePaths.Take(10)) + (spec.ScopePaths.Count > 10 ? $" and {spec.ScopePaths.Count - 10} more" : "")));
        if (spec.Tier is { } tier) facts.Add(new("Risk", tier.ToString()));
        facts.Add(new("Approvals needed", spec.Quorum.ToString(CultureInfo.InvariantCulture)));
        if (spec.OverlapAcknowledgementRequired) lines.Add("Overlapping work exists on these paths; approving in the portal acknowledges it.");
        if (spec.QuarantineAcknowledgementRequired) lines.Add("Quarantined text from the request is shown in the portal; approving there acknowledges it.");

        var cardLinks = new List<CardLink>();
        if (spec.PlanVersion > 0) cardLinks.Add(links.Plan(spec.CaseId, spec.PlanVersion));
        IReadOnlyList<CardAction> actions = [];
        if (DecidedInPortal(spec))
        {
            lines.Add(spec.PortalOnly ? "This decision is made in the portal with step-up sign-in."
                : spec.Kind == GateKind.BudgetExtension ? "This decision is made in the portal, where an approval sets the new cap."
                : "This decision is made in the portal, where an approval records the acknowledgement.");
            cardLinks.Add(links.Gate(spec.CaseId, spec.GateId));
        }
        else
        {
            actions = Actions(spec, proposal);
        }
        cardLinks.Add(links.Case(spec.CaseId));
        return new ChatCard(GateHeadline(spec), lines, facts, actions, cardLinks, Footer(spec.CaseId),
            CommentInput: !DecidedInPortal(spec) && spec.Allows(DecisionKind.RequestChanges));
    }

    /// <summary>The proposal preview stored in <c>proposal.package</c> (the gate adds buttons with its nonce when it opens).</summary>
    public ChatCard Proposal(ProposalSummary proposal)
    {
        var lines = proposal.Options.Select(o =>
            $"Option {o.Id}{(o.Id == proposal.Recommended ? " (recommended)" : "")}: {o.Title}. {o.ScopePaths.Count} files in scope, about {o.EstimatedLines} lines, {o.TestCount} tests.").ToList();
        if (proposal.BlockingFindings.Count > 0) lines.Add($"Critique: blocking findings {string.Join(", ", proposal.BlockingFindings)}.");
        var facts = new List<CardFact> { new("Estimated cost", Usd(proposal.EstimateUsd)) };
        if (proposal.Tier is { } tier) facts.Add(new("Risk", tier));
        return new ChatCard($"Plan v{proposal.PlanVersion} | sha256:{Short(proposal.PlanSha256)}", lines, facts, [],
            [links.Plan(proposal.CaseId, proposal.PlanVersion), links.Case(proposal.CaseId)], Footer(proposal.CaseId));
    }

    /// <summary>The final state of a gate, fanned out to every recorded copy (no buttons).</summary>
    public ChatCard GateClosed(GateSpec spec, GateStatus status, IReadOnlyList<GateDecision> decisions)
    {
        var lines = decisions.Where(d => d.Decision != DecisionKind.Answer)
            .Select(d => $"{Label(d.Decision, d.Option)} at {d.At.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC")
            .ToList();
        return new ChatCard($"{GateHeadline(spec)} | {StatusText(status)}", lines, [], [], [links.Case(spec.CaseId)], Footer(spec.CaseId));
    }

    /// <summary>One reminder rung.</summary>
    public ChatCard Reminder(GateSpec spec, ReminderRung rung, int rungIndex)
    {
        string waiting = rung.MissingRole is { } role ? $" A {Words(role.ToString())} decision is still needed." : "";
        string text = rung.IsExpiry
            ? "This decision expired without a quorum. The case is closing as stale."
            : $"Reminder {rungIndex + 1}: {GateHeadline(spec)} is waiting for a decision.{waiting}";
        CardLink target = DecidedInPortal(spec) ? links.Gate(spec.CaseId, spec.GateId) : links.Case(spec.CaseId);
        return new ChatCard(text, [], [], [], [target], Footer(spec.CaseId));
    }

    /// <summary>A notice only the recipient sees.</summary>
    public ChatCard PrivateNotice(PrivateNoticeRequest request) => new(request.Kind switch
    {
        PrivateNoticeKind.PhiFound => "Your message appears to contain protected health information. AutoDev used only a masked copy and kept the original in restricted storage. Please delete the original message; a privacy ticket tracks it.",
        PrivateNoticeKind.SecretFound => "Your message appears to contain a secret such as a key or token. Rotate it now and delete the message; Security has a rotation ticket.",
        PrivateNoticeKind.SharedChannelRefused => "This channel is shared with another organization, so AutoDev cannot work here. Please post the request in an internal channel.",
        _ => throw new ArgumentOutOfRangeException(nameof(request), request.Kind, null),
    }, [], [], [], [], Footer(request.CaseId));

    /// <summary>A direct message.</summary>
    public ChatCard DirectMessage(DirectMessageRequest request)
    {
        CardLink target = request.GateId is { } gate ? links.Gate(request.CaseId, gate) : links.Case(request.CaseId);
        string text = request.Kind switch
        {
            DirectMessageKind.PortalLink => "A decision is waiting for you. The card could not be delivered in chat; please decide in the portal.",
            DirectMessageKind.CardCopy => "A copy of a decision card for you. Decide in the case thread or in the portal.",
            DirectMessageKind.ChannelFallback => "The case thread is unavailable (the channel was archived or AutoDev was removed). Updates continue in the portal.",
            _ => throw new ArgumentOutOfRangeException(nameof(request), request.Kind, null),
        };
        return new ChatCard(text, [], [], [], [target], Footer(request.CaseId));
    }

    /// <summary>A note in <c>#autodev-ops</c>.</summary>
    public ChatCard OpsNotice(OpsNoticeRequest request)
    {
        string what = request.Kind switch
        {
            OpsNoticeKind.Parked => "parked",
            OpsNoticeKind.Stalled => "stalled",
            OpsNoticeKind.LeaseWaitExceeded => "waiting too long for a repo lease",
            OpsNoticeKind.ParkedOverdue => "parked for over 1 business day",
            _ => throw new ArgumentOutOfRangeException(nameof(request), request.Kind, null),
        };
        string reason = request.ReasonCode is { Length: > 0 } code ? $", reason {code}" : "";
        return new ChatCard($"Case {request.CaseId} is {what} (state {request.State}{reason}).", [], [], [], [links.Case(request.CaseId)], Footer(request.CaseId));
    }

    /// <summary>Removes every sentence that contains a PHI token, so masked PHI never feeds outbound text (Section 6.4).</summary>
    public static string DropSentencesWithPhiTokens(string text) =>
        string.Join(" ", Sentence().Matches(text).Select(m => m.Value.Trim()).Where(s => s.Length > 0 && !PhiToken().IsMatch(s)));

    /// <summary>
    /// True when the gate is decided in the portal only: portal-only gates, and gates whose Approve needs what a chat button
    /// cannot carry, an overlap or quarantine acknowledgement or a BudgetExtension's new cap (review finding FUNC-1).
    /// </summary>
    public static bool DecidedInPortal(GateSpec spec) =>
        spec.PortalOnly || spec.OverlapAcknowledgementRequired || spec.QuarantineAcknowledgementRequired || spec.Kind == GateKind.BudgetExtension;

    private IReadOnlyList<CardAction> Actions(GateSpec spec, ProposalSummary? proposal)
    {
        var actions = new List<CardAction>();
        foreach (DecisionKind decision in spec.AllowedDecisions.Where(d => d != DecisionKind.Answer))
        {
            // Every Approve names its option, even the only one: the gate binds approvals to an option (finding SEC-2).
            IEnumerable<string?> options = decision == DecisionKind.Approve && proposal is { Options.Count: > 0 } ? proposal.Options.Select(o => (string?)o.Id) : [null];
            foreach (string? option in options)
            {
                var value = new GateCardAction(spec.CaseId, spec.GateId, spec.PlanVersion, spec.PlanSha256, spec.Nonce, decision, option);
                string id = (GateCardAction.SlackActionPrefix + decision + (option is null ? "" : "." + option)).ToLowerInvariant();
                actions.Add(new CardAction(id, Label(decision, option), decision is DecisionKind.Reject or DecisionKind.DeclineImplementation ? CardActionStyle.Danger : CardActionStyle.Default, value));
            }
        }
        return actions;
    }

    private static string GateHeadline(GateSpec spec) => spec.Kind switch
    {
        GateKind.PlanApproval => $"Plan v{spec.PlanVersion} ready for approval | sha256:{Short(spec.PlanSha256)}",
        GateKind.ScopeChange => $"Scope change for plan v{spec.PlanVersion} needs approval | sha256:{Short(spec.PlanSha256)}",
        GateKind.Clarification => "Questions before investigating",
        GateKind.DuplicateConfirmation => "Possible duplicate: please confirm",
        GateKind.Escalation => "Escalated: a decision is needed",
        GateKind.BudgetExtension => "Budget extension needs approval",
        _ => throw new ArgumentOutOfRangeException(nameof(spec), spec.Kind, null),
    };

    private static string Label(DecisionKind decision, string? option) => decision switch
    {
        DecisionKind.Approve => option is null ? "Approve" : $"Approve {option}",
        DecisionKind.Reject => "Reject",
        DecisionKind.RequestChanges => "Request changes",
        DecisionKind.DeclineImplementation => "Decline implementation",
        DecisionKind.Answer => "Answer",
        DecisionKind.ConfirmDuplicate => "Confirm duplicate",
        DecisionKind.NotDuplicate => "Not a duplicate",
        DecisionKind.GrantAttempts => "Grant 2 more attempts",
        DecisionKind.RerunInvestigation => "Re-run investigation",
        DecisionKind.Replan => "Re-plan",
        DecisionKind.TakeOver => "Take over",
        DecisionKind.Close => "Close case",
        _ => decision.ToString(),
    };

    private static string StateText(CaseStateName state, InvestigationMode? mode, ParkReason? park) => state switch
    {
        CaseStateName.Received => "Received. Triage in progress. Status updates will be edited into this message.",
        CaseStateName.Triaging => "Triage in progress.",
        CaseStateName.AwaitingClarification => "Waiting for clarification from the requester.",
        CaseStateName.AwaitingDuplicateConfirmation => "Possible duplicate; waiting for confirmation.",
        CaseStateName.Investigating => mode switch
        {
            InvestigationMode.Feature => "Impact analysis in progress.",
            InvestigationMode.Shadow => "Shadow investigation in progress.",
            _ => "Investigation in progress.",
        },
        CaseStateName.Planning => "Planning in progress.",
        CaseStateName.AwaitingApproval => "Plan ready for approval.",
        CaseStateName.AwaitingRepoLease => "Approved. Waiting for the repository lease.",
        CaseStateName.Implementing => "Implementation in progress.",
        CaseStateName.Verifying => "Verification in progress.",
        CaseStateName.AwaitingScopeApproval => "Scope change waiting for approval.",
        CaseStateName.AwaitingBudgetApproval => "Budget extension waiting for approval.",
        CaseStateName.Publishing => "Publishing the draft PR.",
        CaseStateName.InReview => "In review: the draft PR is waiting for human review. AutoDev does not merge.",
        CaseStateName.Revising => "Revising the draft PR after review.",
        CaseStateName.Escalated => "Escalated to the case owner.",
        CaseStateName.Paused => "Paused by a kill switch or an operator.",
        CaseStateName.Parked => $"Parked ({park?.ToString() ?? "InfrastructureFault"}). The platform team has been notified.",
        CaseStateName.Completed => "Completed: the PR was merged.",
        CaseStateName.ClosedUnmerged => "Closed: the PR was closed without merging.",
        CaseStateName.ProposalOnly => "Proposal only: a human implements this change.",
        CaseStateName.Rejected => "Rejected. Case closed.",
        CaseStateName.Duplicate => "Closed as a duplicate.",
        CaseStateName.OutOfScope => "Closed: out of scope for AutoDev.",
        CaseStateName.Stale => "Closed as stale.",
        CaseStateName.HandedOff => "Handed off to a human.",
        CaseStateName.Cancelled => "Cancelled.",
        CaseStateName.Abandoned => "Abandoned.",
        CaseStateName.Observed => "Shadow run finished.",
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, null),
    };

    private static string StatusText(GateStatus status) => status switch
    {
        GateStatus.ChangesRequested => "Changes requested",
        _ => status.ToString(),
    };

    private static string Usd(decimal value) => "$" + value.ToString("0.00", CultureInfo.InvariantCulture);

    private static string Short(string sha) => sha.Length > 8 ? sha[..8] : sha;

    private static string Words(string pascal) => PascalWord().Replace(pascal, " $1").Trim().ToLowerInvariant();

    [GeneratedRegex(@"[^.!?\n]+[.!?]?", RegexOptions.CultureInvariant, 2000)]
    private static partial Regex Sentence();

    [GeneratedRegex(@"\[(?:PHI masked: [a-z ]+|(?:SSN|MRN|DOB|PERSON|PHONE|EMAIL|ADDRESS|NPI|CREDIT_CARD|ROOM|UNIT|DATE_OF_CARE|AGE_OVER_89)_\d+)\]", RegexOptions.CultureInvariant, 2000)]
    private static partial Regex PhiToken();

    [GeneratedRegex(@"(?<!^)([A-Z])", RegexOptions.CultureInvariant, 2000)]
    private static partial Regex PascalWord();
}
