using System.Text.Json;
using AutoDev.Activities.Integrations.Artifacts;
using AutoDev.Activities.Integrations.Control;
using AutoDev.Activities.Integrations.Ingest;
using AutoDev.Activities.Integrations.Ops;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Audit;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Data.Idempotency;
using AutoDev.Data.Ledger;
using AutoDev.GitHubApps.Directory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Temporalio.Activities;

namespace AutoDev.Activities.Integrations.Chat;

/// <summary>
/// Chat writes (spec Sections 2.3 rows 4, 22, 23 and 33, 2.4, 8.5, 8.6, 10.4 to 10.6). Every write is idempotent by the
/// Section 10.4 key, passes the K2 gate and outbound DLP, is ledgered, and fails with the exact Section 10.6 chat types.
/// Notifications are best effort: the workflow turns exhausted retries into <c>NotificationDebt</c>, never a park.
/// </summary>
public sealed class ChatActivities(
    ChatChannels channels,
    CardComposer composer,
    ArtifactWriter artifacts,
    IIdempotencyStore idempotency,
    IPrincipalDirectory directory,
    ILedgerStore ledger,
    OutboundPosts posts,
    SideEffectGate gate,
    GuardrailService guardrails,
    IOptions<ChatOptions> options,
    TimeProvider time,
    ILogger<ChatActivities> logger) : IChatActivities
{
    /// <summary>After this long undelivered, a gate card also goes out as portal-link DMs (Section 10.6).</summary>
    public static readonly TimeSpan PortalLinkAfter = TimeSpan.FromHours(1);

    private const string Actor = "autodev-integrations";
    private static readonly TimeSpan KeepRefs = TimeSpan.FromDays(180);

    /// <inheritdoc />
    public Task<ChatMessageRef> PostCaseCardAsync(CaseCard card) => UpsertCaseCardAsync(card, "post-case-card");

    /// <inheritdoc />
    public Task<ChatMessageRef> UpdateCaseCardAsync(CaseCard card) => UpsertCaseCardAsync(card, "update-case-card");

    /// <inheritdoc />
    public Task<ChatMessageRef> PostThreadMessageAsync(ThreadMessageRequest request) =>
        GuardAsync(request.CaseId, "thread-message", async ct =>
        {
            bool status = request.Kind is ThreadMessageKind.Paused or ThreadMessageKind.Resumed or ThreadMessageKind.Parked;
            await gate.EnsureAllowedAsync(request.Tenant, request.Channel.ThreadKey(), request.Pr?.Repo, status, ct);
            ChatCard card = composer.ThreadMessage(request);
            return await OnceAsync($"chat:{request.CaseId}:evt:{request.EventKey}", request.Tenant, request.CaseId, "chat.posted", card, null, ct,
                () => Post(request.Tenant, request.CaseId, request.Channel, card, ct));
        });

    /// <inheritdoc />
    public Task<GateCardDelivery> PostGateCardAsync(GateSpec spec) =>
        GuardAsync(spec.CaseId, "gate-card", async ct =>
        {
            await gate.EnsureAllowedAsync(spec.Tenant, spec.Channel.ThreadKey(), null, false, ct);
            string key = $"chat:gate:{spec.GateId}:{spec.Nonce}:{spec.Channel.ThreadKey()}";
            string portalKey = $"chat:gate:{spec.GateId}:{spec.Nonce}:portal-link";
            try
            {
                ChatCard card = composer.GateCard(spec, await ProposalAsync(spec.Subject, ct), await QuestionsAsync(spec.Subject, ct));
                ChatMessageRef posted = await OnceAsync(key, spec.Tenant, spec.CaseId, "chat.gate_card.posted", card, spec.Subject, ct, () => Post(spec.Tenant, spec.CaseId, spec.Channel, card, ct));
                bool portalLinkSent = await idempotency.TryGetAsync(portalKey, ct) is not null;
                return new GateCardDelivery([new CardCopy(posted.Platform, posted.Channel, posted.MessageId)], portalLinkSent);
            }
            catch (ChatDeliveryException) when (time.GetUtcNow() - FirstScheduled() >= PortalLinkAfter)
            {
                await SendPortalLinksAsync(spec, portalKey, ct);
                throw;
            }
        });

    /// <inheritdoc />
    public Task<ChatMessageRef> PostReminderAsync(GateReminderRequest request) =>
        GuardAsync(request.Spec.CaseId, "reminder", async ct =>
        {
            GateSpec spec = request.Spec;
            await gate.EnsureAllowedAsync(spec.Tenant, spec.Channel.ThreadKey(), null, false, ct);
            ChatCard card = composer.Reminder(spec, request.Rung, request.RungIndex);
            return await OnceAsync($"chat:gate:{spec.GateId}:reminder:{request.RungIndex}", spec.Tenant, spec.CaseId, "chat.gate_reminder.posted", card, null, ct, async () =>
            {
                ActorRole? role = request.Rung.Audience switch
                {
                    ReminderAudience.EngineeringManager => ActorRole.EngineeringManager,
                    ReminderAudience.Director => ActorRole.Director,
                    _ => null,
                };
                string? recipient = request.Rung.Audience == ReminderAudience.DirectMessage ? spec.CaseOwnerOid
                    : role is { } r ? spec.Eligible.FirstOrDefault(e => e.Value.Contains(r)).Key : null;
                // TODO(spec §8.4): the TeamChannel rung posts to the owning team's channel once the service catalog exposes it; until then it uses the thread.
                return recipient is null ? await Post(spec.Tenant, spec.CaseId, spec.Channel, card, ct) : await DirectAsync(spec.Tenant, spec.CaseId, spec.Channel.Platform, recipient, card, ct);
            });
        });

    /// <inheritdoc />
    public Task UpdateGateCardAsync(GateCardUpdate update) =>
        GuardAsync(update.Spec.CaseId, "gate-card-update", async ct =>
        {
            ChatCard card = composer.GateClosed(update.Spec, update.Status, update.Decisions);
            ChatDeliveryException? firstFailure = null;
            foreach (CardCopy copy in update.Copies)
            {
                try
                {
                    await channels.For(copy.Platform).UpdateAsync(new ChatMessageRef(copy.Platform, copy.Channel, copy.MessageId), card, ct);
                }
                catch (ChatDeliveryException e) when (e.ErrorType == ErrorTypes.MessageNotFound)
                {
                    // A deleted copy needs no final state.
                }
                catch (ChatDeliveryException e)
                {
                    firstFailure ??= e;
                }
            }
            if (firstFailure is not null) throw firstFailure;
            await AppendAsync(update.Spec.Tenant, update.Spec.CaseId, $"chat:gate:{update.Spec.GateId}:{update.Spec.Nonce}:final:{update.Status}",
                "chat.gate_card.updated", update.Spec.GateId, ct);
            return true;
        });

    /// <inheritdoc />
    public Task<ChatMessageRef> PostPrivateNoticeAsync(PrivateNoticeRequest request) =>
        GuardAsync(request.CaseId, "private-notice", async ct =>
        {
            ChatCard card = composer.PrivateNotice(request);
            return await OnceAsync($"chat:{request.CaseId}:{request.EventKey}:{request.RecipientOid}", request.Tenant, request.CaseId, "chat.private_notice.posted", card, null, ct, async () =>
            {
                string user = await UserIdAsync(request.Channel.Platform, request.RecipientOid, ct);
                await EnsureCleanAsync(request.Tenant, request.CaseId, card, ct);
                return await channels.For(request.Channel.Platform).PostPrivateAsync(request.Channel.Channel, request.Channel.Thread, user, card, ct);
            });
        });

    /// <inheritdoc />
    public Task<ChatMessageRef> PostDirectMessageAsync(DirectMessageRequest request) =>
        GuardAsync(request.CaseId, "direct-message", async ct =>
        {
            await gate.EnsureAllowedAsync(request.Tenant, null, null, request.Kind == DirectMessageKind.ChannelFallback, ct);
            ChatCard card = composer.DirectMessage(request);
            return await OnceAsync($"chat:{request.CaseId}:{request.EventKey}:{request.RecipientOid}", request.Tenant, request.CaseId, "chat.direct.posted", card, null, ct,
                () => DirectAsync(request.Tenant, request.CaseId, request.Platform, request.RecipientOid, card, ct));
        });

    /// <inheritdoc />
    public Task<ChatMessageRef> PostOpsNoticeAsync(OpsNoticeRequest request) =>
        GuardAsync(request.CaseId, "ops-notice", async ct =>
        {
            ChatCard card = composer.OpsNotice(request);
            return await OnceAsync($"chat:{request.CaseId}:ops:{request.EventKey}", request.Tenant, request.CaseId, "chat.ops_notice.posted", card, null, ct, async () =>
            {
                await EnsureCleanAsync(request.Tenant, request.CaseId, card, ct);
                return await channels.For(options.Value.OpsPlatform).PostAsync(options.Value.OpsChannel, null, card, ct);
            });
        });

    /// <inheritdoc />
    public async Task<ProposalRendering> RenderProposalAsync(RenderProposalRequest request)
    {
        CancellationToken ct = ActivityFailures.Token;
        // The plan digest binds approvals to the options and the risk evaluation (Section 8.4).
        string planSha256 = IdempotencyKeys.InputSha256([request.OptionsRef, request.RiskRef]);
        ProposalSummary summary;
        using (JsonDocument plan = await artifacts.ReadJsonAsync(request.OptionsRef, ct))
        using (JsonDocument critique = await artifacts.ReadJsonAsync(request.CritiqueRef, ct))
        using (JsonDocument risk = await artifacts.ReadJsonAsync(request.RiskRef, ct))
        {
            summary = PlanReader.Summarize(request.Scope.CaseId, request.PlanVersion, planSha256, request.EstimateUsd, plan.RootElement, critique.RootElement, risk.RootElement);
        }

        ChatCard card = composer.Proposal(summary);
        string host = options.Value.PortalBaseUrl.Host;
        var inputs = new List<ArtifactRef> { request.OptionsRef, request.CritiqueRef, request.RiskRef };
        inputs.AddRange(new[] { request.DiagnosisRef, request.ImpactRef, request.ReproResultRef, request.QuarantineRef }.OfType<ArtifactRef>());
        ArtifactRef proposalRef = await artifacts.PutJsonAsync(request.Scope, ArtifactTypes.ProposalPackage, "RenderProposal", new
        {
            summary,
            request.SecuritySensitive,
            quarantinePresent = request.QuarantineRef is not null,
            markdown = PlanReader.Markdown(summary),
            slack = new SlackBlockKitRenderer(host).Render(card),
            teams = new AdaptiveCardRenderer(host).Render(card),
        }, inputs, cancellationToken: ct);
        return new ProposalRendering(proposalRef, planSha256);
    }

    private Task<ChatMessageRef> UpsertCaseCardAsync(CaseCard card, string operation) =>
        GuardAsync(card.CaseId, operation, async ct =>
        {
            bool status = card.State is CaseStateName.Paused or CaseStateName.Parked;
            await gate.EnsureAllowedAsync(card.Tenant, card.Channel.ThreadKey(), card.Pr?.Repo, status, ct);
            BriefFields? brief = card.BriefRef is { } briefRef && !card.SecuritySensitive ? await BriefAsync(briefRef, ct) : null;
            ChatCard rendered = composer.CaseCard(card, brief);
            await EnsureCleanAsync(card.Tenant, card.CaseId, rendered, ct);

            string key = IdempotencyKeys.ChatPost(card.CaseId, card.CardType);
            ChatMessageRef? existing = card.Existing ?? await idempotency.TryGetAsync<ChatMessageRef>(key, ct);
            if (existing is not null)
            {
                try
                {
                    ChatMessageRef updated = await channels.For(existing.Platform).UpdateAsync(existing, rendered, ct);
                    await posts.RecordAsync(card.Tenant, card.CaseId, $"{key}:{updated.MessageId}:{LedgerHasher.Sha256Hex(rendered.AllText())}", OutboundTarget.ChatPost,
                        Describe(updated), rendered.AllText(), card.BriefRef, ct);
                    logger.ChatPosted(card.CaseId, existing.Platform.ToString(), "update", true);
                    return updated;
                }
                catch (ChatDeliveryException e) when (e.ErrorType == ErrorTypes.MessageNotFound)
                {
                    // message_not_found: the card was deleted, so it is posted again (Section 10.5).
                }
            }
            ChatMessageRef posted = await PostCardAsync(card, rendered, ct);
            DateTimeOffset now = time.GetUtcNow();
            await idempotency.PutIfAbsentAsync(key, "chat", posted, now, now + KeepRefs, ct);
            await AppendAsync(card.Tenant, card.CaseId, $"{key}:{posted.MessageId}", "chat.case_card.posted", Describe(posted), ct);
            await posts.RecordAsync(card.Tenant, card.CaseId, $"{key}:{posted.MessageId}:{LedgerHasher.Sha256Hex(rendered.AllText())}", OutboundTarget.ChatPost,
                Describe(posted), rendered.AllText(), card.BriefRef, ct);
            logger.ChatPosted(card.CaseId, posted.Platform.ToString(), "post", false);
            return posted;
        });

    private Task<ChatMessageRef> PostCardAsync(CaseCard card, ChatCard rendered, CancellationToken ct)
    {
        if (card.CardType == CardTypes.Shadow)
        {
            string shadow = options.Value.ShadowChannels.TryGetValue(card.Channel.Platform, out string? channel) ? channel
                : throw new ChatDeliveryException(ErrorTypes.ChannelNotFound, false);
            return channels.For(card.Channel.Platform).PostAsync(shadow, null, rendered, ct);
        }
        return channels.For(card.Channel.Platform).PostAsync(card.Channel.Channel, card.Channel.Thread, rendered, ct);
    }

    private async Task<ChatMessageRef> Post(string tenant, string caseId, ChannelRef channel, ChatCard card, CancellationToken ct)
    {
        await EnsureCleanAsync(tenant, caseId, card, ct);
        return await channels.For(channel.Platform).PostAsync(channel.Channel, channel.Thread, card, ct);
    }

    private async Task<ChatMessageRef> DirectAsync(string tenant, string caseId, ChatPlatform platform, string recipientOid, ChatCard card, CancellationToken ct)
    {
        await EnsureCleanAsync(tenant, caseId, card, ct);
        string user = await UserIdAsync(platform, recipientOid, ct);
        return await channels.For(platform).PostDirectAsync(user, card, ct);
    }

    private async Task SendPortalLinksAsync(GateSpec spec, string portalKey, CancellationToken ct)
    {
        foreach (string oid in spec.Eligible.Keys.Order(StringComparer.Ordinal).Take(20))
        {
            var request = new DirectMessageRequest(spec.Tenant, spec.CaseId, spec.Channel.Platform, oid, DirectMessageKind.PortalLink, $"gate:{spec.GateId}:{spec.Nonce}:portal-link", spec.GateId);
            try
            {
                ChatCard card = composer.DirectMessage(request);
                await OnceAsync($"{portalKey}:{oid}", spec.Tenant, spec.CaseId, "chat.portal_link.posted", card, null, ct, () => DirectAsync(spec.Tenant, spec.CaseId, request.Platform, oid, card, ct));
            }
            catch (ChatDeliveryException e)
            {
                logger.ChatFailed(spec.CaseId, "portal-link", e.ErrorType);
            }
        }
        DateTimeOffset now = time.GetUtcNow();
        await idempotency.PutIfAbsentAsync(portalKey, "chat", new { sentAt = now }, now, now + KeepRefs, ct);
    }

    // Outbound DLP on the rendered text (Section 6.4): a hit blocks the post (non-retryable DlpBlocked) and counts toward K2.
    // A case whose intake held PHI is checked as a patient context (finding HYG-6).
    private async Task EnsureCleanAsync(string tenant, string caseId, ChatCard card, CancellationToken ct)
    {
        bool casePhi = await ledger.CaseHadPhiAsync(tenant, caseId, ct);
        IReadOnlyList<string> findings = OutboundDlp.BlockingTypes(OutboundTarget.ChatPost, card.AllText(), casePhi);
        if (findings.Count == 0) return;
        logger.DlpBlocked(caseId, OutboundTarget.ChatPost.ToString(), string.Join(',', findings));
        await guardrails.RecordAsync(new GuardrailEventRequest(tenant, caseId, GuardrailEventType.DlpBlocked, $"chat:{LedgerHasher.Sha256Hex(card.AllText())}", time.GetUtcNow()), ct);
        throw new ChatDeliveryException(ErrorTypes.DlpBlocked, false);
    }

    // Posts once per Section 10.4 key, then ledgers it and records it for the outbound PHI sweep (Section 6.4).
    private async Task<ChatMessageRef> OnceAsync(string key, string tenant, string caseId, string action, ChatCard card, ArtifactRef? contentRef,
        CancellationToken ct, Func<Task<ChatMessageRef>> post)
    {
        if (await idempotency.TryGetAsync<ChatMessageRef>(key, ct) is { } existing) return existing;
        ChatMessageRef posted = await post();
        DateTimeOffset now = time.GetUtcNow();
        ChatMessageRef stored = await idempotency.PutIfAbsentAsync(key, "chat", posted, now, now + KeepRefs, ct);
        await AppendAsync(tenant, caseId, key, action, Describe(stored), ct);
        await posts.RecordAsync(tenant, caseId, key, OutboundTarget.ChatPost, Describe(stored), card.AllText(), contentRef, ct);
        logger.ChatPosted(caseId, stored.Platform.ToString(), action, false);
        return stored;
    }

    private async Task<string> UserIdAsync(ChatPlatform platform, string oid, CancellationToken ct)
    {
        if (platform == ChatPlatform.Teams) return oid;   // Teams addresses users by their Entra object ID (aadObjectId).
        PrincipalRecord? record = await directory.FindAsync(oid, ct);
        return record?.SlackUserId ?? throw new ChatDeliveryException(ErrorTypes.ChannelNotFound, false);
    }

    private async Task<BriefFields?> BriefAsync(ArtifactRef briefRef, CancellationToken ct)
    {
        using JsonDocument document = await artifacts.ReadJsonAsync(briefRef, ct);
        return BriefFields.From(document.RootElement);
    }

    private async Task<ProposalSummary?> ProposalAsync(ArtifactRef? subject, CancellationToken ct)
    {
        if (subject is not { Type: ArtifactTypes.ProposalPackage }) return null;
        using JsonDocument document = await artifacts.ReadJsonAsync(subject, ct);
        return document.RootElement.GetProperty("summary").Deserialize<ProposalSummary>(ArtifactJson.Options);
    }

    private async Task<IReadOnlyList<string>> QuestionsAsync(ArtifactRef? subject, CancellationToken ct)
    {
        if (subject is not { Type: ArtifactTypes.IntakeQuestions }) return [];
        using JsonDocument document = await artifacts.ReadJsonAsync(subject, ct);
        return document.RootElement.TryGetProperty("questions", out JsonElement questions) && questions.ValueKind == JsonValueKind.Array
            ? questions.EnumerateArray().Where(q => q.ValueKind == JsonValueKind.String).Select(q => q.GetString()!).Take(3).ToList()
            : [];
    }

    private async Task<T> GuardAsync<T>(string caseId, string operation, Func<CancellationToken, Task<T>> body)
    {
        try
        {
            return await body(ActivityFailures.Token);
        }
        catch (ChatDeliveryException e)
        {
            logger.ChatFailed(caseId, operation, e.ErrorType);
            throw e.Retryable ? ActivityFailures.Retryable(e.ErrorType, e.RetryAfter) : ActivityFailures.NonRetryable(e.ErrorType);
        }
    }

    private Task<LedgerReceipt> AppendAsync(string tenant, string caseId, string eventKey, string action, string objectRef, CancellationToken ct) =>
        ledger.AppendAsync(new LedgerEventInput(tenant, caseId, eventKey, ActorKind.System, Actor, action, objectRef, null, null, null, null, time.GetUtcNow()), ct);

    private static string Describe(ChatMessageRef message) => $"{message.Platform.ToString().ToLowerInvariant()}:{message.Channel}/{message.MessageId}";

    private DateTimeOffset FirstScheduled() =>
        ActivityExecutionContext.HasCurrent ? new DateTimeOffset(DateTime.SpecifyKind(ActivityExecutionContext.Current.Info.ScheduledTime, DateTimeKind.Utc)) : time.GetUtcNow();
}
