using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Catalog;
using Temporalio.Activities;

namespace AutoDev.Contracts.Activities;

/// <summary>
/// Chat and notification writes (spec Sections 2.3 rows 4, 22, 23 and 33, 2.4, 10.5). Best effort: exhausting retries
/// sets <c>NotificationDebt</c> and never parks a case. Every write passes outbound DLP and uses allowlisted fields.
/// </summary>
[ActivityInterface(TaskQueues.Integrations, ImplementingGroups.Integrations)]
public interface IChatActivities
{
    /// <summary>Posts the case card (or edits the stored one); <c>message_not_found</c> re-posts.</summary>
    [Activity(ActivityNames.PostCaseCard)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Chat), "(caseId, cardType) maps to the stored message reference")]
    Task<ChatMessageRef> PostCaseCardAsync(CaseCard card);

    /// <summary>Edits the case card in place (<c>chat.update</c>, Teams activity update).</summary>
    [Activity(ActivityNames.UpdateCaseCard)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Chat), "edit in place by (caseId, cardType); ChatDetached at close-out")]
    Task<ChatMessageRef> UpdateCaseCardAsync(CaseCard card);

    /// <summary>Posts a templated thread message.</summary>
    [Activity(ActivityNames.PostThreadMessage)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Chat), "(caseId, eventKey) maps to the stored message reference")]
    Task<ChatMessageRef> PostThreadMessageAsync(ThreadMessageRequest request);

    /// <summary>Posts the gate card (and DM copies), recording every copy; after 1 h undelivered, DMs a portal link.</summary>
    [Activity(ActivityNames.PostGateCard)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.GateCard), "(gateId, nonce, channel) maps to the recorded copy")]
    Task<GateCardDelivery> PostGateCardAsync(GateSpec spec);

    /// <summary>Posts one reminder rung.</summary>
    [Activity(ActivityNames.PostReminder)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Chat), "(gateId, rungIndex)")]
    Task<ChatMessageRef> PostReminderAsync(GateReminderRequest request);

    /// <summary>Updates every recorded copy with the final gate state; runs even after a cancellation request.</summary>
    [Activity(ActivityNames.UpdateGateCard)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.ChatDetached), "edit each recorded copy in place")]
    Task UpdateGateCardAsync(GateCardUpdate update);

    /// <summary>A notice only the recipient sees (PHI found, secret found, shared channel refused).</summary>
    [Activity(ActivityNames.PostPrivateNotice)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Chat), "(caseId, eventKey, recipient)")]
    Task<ChatMessageRef> PostPrivateNoticeAsync(PrivateNoticeRequest request);

    /// <summary>A direct message (portal link, card copy, channel fallback).</summary>
    [Activity(ActivityNames.PostDirectMessage)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Chat), "(caseId, eventKey, recipient)")]
    Task<ChatMessageRef> PostDirectMessageAsync(DirectMessageRequest request);

    /// <summary>A note in <c>#autodev-ops</c> (parking, stalls).</summary>
    [Activity(ActivityNames.PostOpsNotice)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Chat), "(caseId, eventKey)")]
    Task<ChatMessageRef> PostOpsNoticeAsync(OpsNoticeRequest request);

    /// <summary>Renders <c>proposal.package</c> (Markdown, Block Kit, Adaptive Card) from allowlisted fields and computes the plan digest.</summary>
    [Activity(ActivityNames.RenderProposal)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.ArtifactIo), "content-addressed output")]
    Task<ProposalRendering> RenderProposalAsync(RenderProposalRequest request);
}
