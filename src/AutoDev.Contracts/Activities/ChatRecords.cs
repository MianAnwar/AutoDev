using System.Text.Json.Serialization;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;

// Request and response records of IChatActivities (spec Sections 2.3 rows 4, 22 and 33, 2.4, 10.5).
// Every request carries refs and enums only; the activity renders text from allowlisted fields and escapes model text per channel.
namespace AutoDev.Contracts.Activities;

/// <summary>A posted chat message: the Slack <c>ts</c> or Teams activity ID in a channel or DM.</summary>
public sealed record ChatMessageRef(ChatPlatform Platform, string Channel, string MessageId, string? ThreadId = null);

/// <summary>Card types; <c>(caseId, cardType)</c> is the idempotency key of a card post (Section 10.4).</summary>
public static class CardTypes
{
    /// <summary>The case card in the requester's thread, edited in place.</summary>
    public const string Case = "case";
    /// <summary>L0: the one acknowledgement in the requester channel.</summary>
    public const string ShadowAck = "shadow-ack";
    /// <summary>L0: the case card in <c>#autodev-shadow</c>.</summary>
    public const string Shadow = "shadow";
    /// <summary>Security-sensitive: the thread card that says only "Routed to Security".</summary>
    public const string RoutedToSecurity = "routed-to-security";
}

/// <summary>Input of <c>PostCaseCard</c> and <c>UpdateCaseCard</c>: what the card shows, as state and refs.</summary>
/// <param name="CardType">A <see cref="CardTypes"/> value.</param>
/// <param name="Existing">The posted card to edit in place; <c>message_not_found</c> re-posts it.</param>
public sealed record CaseCard(
    string Tenant,
    string CaseId,
    string CardType,
    ChannelRef Channel,
    CaseStateName State,
    InvestigationMode? Mode = null,
    RiskTier? Tier = null,
    ArtifactRef? BriefRef = null,
    ArtifactRef? ProposalRef = null,
    PrRef? Pr = null,
    string? JiraKey = null,
    bool SecuritySensitive = false,
    ChatMessageRef? Existing = null,
    ParkReason? ParkReason = null,
    decimal SpentUsd = 0);

/// <summary>Templated thread posts (spec Section 4.4 actions). The text is rendered by code; no free text travels here.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ThreadMessageKind>))]
public enum ThreadMessageKind
{
    OutOfScope,
    Duplicate,
    StaleClosing,
    ShadowOutput,
    ProposalOnly,
    Rejected,
    PrOpened,
    PrNudge,
    StalePr,
    CiRerunRequested,
    CiRerunOverdue,
    RevisionAbandoned,
    Escalated,
    Parked,
    Paused,
    Resumed,
    Cancelled,
    HandedOff,
    Abandoned,
    Completed,
    ClosedUnmerged,
}

/// <summary>Input of <c>PostThreadMessage</c>.</summary>
/// <param name="EventKey">Idempotency key within the case, for example <c>pr-opened</c> or <c>parked:3</c>.</param>
/// <param name="ReasonCode">A stable code rendered by a template, never free text.</param>
public sealed record ThreadMessageRequest(
    string Tenant,
    string CaseId,
    ChannelRef Channel,
    ThreadMessageKind Kind,
    string EventKey,
    IReadOnlyList<ArtifactRef> Refs,
    string? ReasonCode = null,
    PrRef? Pr = null);

/// <summary>Result of <c>PostGateCard</c>: every delivered copy, recorded in <c>gate.cards[]</c>.</summary>
/// <param name="PortalLinkSent">True when the card could not be delivered for 1 h and a portal link went by DM.</param>
public sealed record GateCardDelivery(IReadOnlyList<CardCopy> Copies, bool PortalLinkSent = false);

/// <summary>Input of <c>PostReminder</c>: rung <paramref name="RungIndex"/> of the snapshotted ladder.</summary>
public sealed record GateReminderRequest(GateSpec Spec, ReminderRung Rung, int RungIndex);

/// <summary>Input of <c>UpdateGateCard</c>: the final state, fanned out to every recorded copy.</summary>
public sealed record GateCardUpdate(GateSpec Spec, GateStatus Status, IReadOnlyList<GateDecision> Decisions, IReadOnlyList<CardCopy> Copies);

/// <summary>Private notices that only the recipient sees (Slack ephemeral; Teams proactive 1:1).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PrivateNoticeKind>))]
public enum PrivateNoticeKind
{
    /// <summary>PHI found: the original is still visible in the channel and should be deleted.</summary>
    PhiFound,
    /// <summary>A secret was found: rotate it and delete the message.</summary>
    SecretFound,
    /// <summary>The channel is shared with another organization; AutoDev refuses.</summary>
    SharedChannelRefused,
}

/// <summary>Input of <c>PostPrivateNotice</c>.</summary>
public sealed record PrivateNoticeRequest(string Tenant, string CaseId, ChannelRef Channel, string RecipientOid, PrivateNoticeKind Kind, string EventKey);

/// <summary>Direct-message kinds (Slack <c>conversations.open</c>; Teams proactive 1:1).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DirectMessageKind>))]
public enum DirectMessageKind
{
    /// <summary>A gate card was not delivered for 1 h: send a portal link.</summary>
    PortalLink,
    /// <summary>A DM copy of a gate card (recorded in <c>gate.cards[]</c>).</summary>
    CardCopy,
    /// <summary>Archived channel or <c>not_in_channel</c>: fall back to the case owner.</summary>
    ChannelFallback,
}

/// <summary>Input of <c>PostDirectMessage</c>.</summary>
public sealed record DirectMessageRequest(string Tenant, string CaseId, ChatPlatform Platform, string RecipientOid, DirectMessageKind Kind, string EventKey, string? GateId = null);

/// <summary>Notices to <c>#autodev-ops</c>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<OpsNoticeKind>))]
public enum OpsNoticeKind
{
    Parked,
    Stalled,
    LeaseWaitExceeded,
    ParkedOverdue,
}

/// <summary>Input of <c>PostOpsNotice</c>.</summary>
public sealed record OpsNoticeRequest(string Tenant, string CaseId, OpsNoticeKind Kind, string EventKey, CaseStateName State, string? ReasonCode = null);

/// <summary>Input of <c>RenderProposal</c> (Section 2.3 row 22): renders <c>proposal.package</c> from allowlisted fields.</summary>
public sealed record RenderProposalRequest(
    Artifacts.ArtifactScope Scope,
    int PlanVersion,
    ArtifactRef OptionsRef,
    ArtifactRef CritiqueRef,
    ArtifactRef RiskRef,
    ChatPlatform Platform,
    decimal EstimateUsd,
    bool SecuritySensitive,
    ArtifactRef? DiagnosisRef = null,
    ArtifactRef? ImpactRef = null,
    ArtifactRef? ReproResultRef = null,
    ArtifactRef? QuarantineRef = null);

/// <summary>Result of <c>RenderProposal</c>: the package and the plan digest approvals bind to.</summary>
public sealed record ProposalRendering(ArtifactRef ProposalRef, string PlanSha256);
