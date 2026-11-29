using System.Security.Cryptography;
using System.Text;
using AutoDev.Contracts.Model;

namespace AutoDev.Contracts;

/// <summary>Idempotency keys per side effect, exactly as spec Section 10.4 writes them.</summary>
public static class IdempotencyKeys
{
    /// <summary>Inbound Slack event: <c>slack:{team_id}:{event_id}</c>, unique in <c>inbox_events</c>, kept 25 h or more.</summary>
    public static string SlackEvent(string teamId, string eventId) => $"slack:{teamId}:{eventId}";

    /// <summary>Slack interaction: <c>slack-int:{team_id}:{message_ts}:{action_id}:{action_ts}:{user_id}</c>.</summary>
    public static string SlackInteraction(string teamId, string messageTs, string actionId, string actionTs, string userId) =>
        $"slack-int:{teamId}:{messageTs}:{actionId}:{actionTs}:{userId}";

    /// <summary>Teams activity: <c>teams:{tenantId}:{activity.id}</c>.</summary>
    public static string TeamsActivity(string tenantId, string activityId) => $"teams:{tenantId}:{activityId}";

    /// <summary>GitHub webhook: <c>gh:{X-GitHub-Delivery}</c>, kept at least 45 days.</summary>
    public static string GitHubDelivery(string deliveryId) => $"gh:{deliveryId}";

    /// <summary>How long each inbox key family must be kept for deduplication.</summary>
    public static TimeSpan RetentionFor(string inboxKey) =>
        inboxKey.StartsWith("gh:", StringComparison.Ordinal) ? TimeSpan.FromDays(45) : TimeSpan.FromHours(25);

    /// <summary>Gate decision Update ID: <c>{gateId}:{actorOid}:{nonce}</c>.</summary>
    public static string GateDecisionUpdateId(string gateId, string actorOid, string nonce) => $"{gateId}:{actorOid}:{nonce}";

    /// <summary>LLM step output: <c>{caseId}:{phase}:a{attempt}:{step}:{inputSha256}</c>.</summary>
    public static string LlmStep(string caseId, PhaseKind phase, int attempt, string step, string inputSha256) =>
        $"{caseId}:{phase.Slug()}:a{attempt}:{step}:{inputSha256}";

    /// <summary>
    /// The SHA-256 of an ordered input list (<c>type:sha256</c> lines). Workflows compute it to build
    /// <see cref="LlmStep"/> keys deterministically.
    /// </summary>
    public static string InputSha256(IEnumerable<ArtifactRef> inputs)
    {
        var text = new StringBuilder();
        foreach (ArtifactRef input in inputs) text.Append(input.Type).Append(':').Append(input.Sha256).Append('\n');
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    /// <summary>Agent checkpoint If-Match tuple <c>(agentRunId, attempt, turn)</c>.</summary>
    public static string AgentCheckpoint(string agentRunId, int attempt, int turn) => $"{agentRunId}:{attempt}:{turn}";

    /// <summary>Chat post: <c>(caseId, cardType)</c> maps to the stored message reference; updates edit in place.</summary>
    public static string ChatPost(string caseId, string cardType) => $"chat:{caseId}:{cardType}";

    /// <summary>The Jira label searched before create: the case ID itself (<c>AD-2026-...</c>).</summary>
    public static string JiraLabel(string caseId) => Identifiers.RequireCaseId(caseId);

    /// <summary>Branch on the bot-org fork: <c>autodev/{caseId}/v{planVersion}</c>.</summary>
    public static string Branch(string caseId, int planVersion) => $"autodev/{Identifiers.RequireCaseId(caseId)}/v{planVersion}";

    /// <summary>The PR head looked up before create: <c>{forkOwner}:{branch}</c>.</summary>
    public static string ForkHead(string forkOwner, string branch) => $"{forkOwner}:{branch}";

    /// <summary>Hidden PR comment marker <c>&lt;!-- autodev:{caseId}:{eventKey} --&gt;</c>, searched before posting.</summary>
    public static string PrCommentMarker(string caseId, string eventKey) => $"<!-- autodev:{caseId}:{eventKey} -->";

    /// <summary>CI re-run request marker <c>&lt;!-- autodev:{caseId}:ci-rerun:{runId} --&gt;</c>.</summary>
    public static string CiRerunMarker(string caseId, long runId) => PrCommentMarker(caseId, $"ci-rerun:{runId}");

    /// <summary>Repo lease ID <c>{caseId}:{attempt}</c>.</summary>
    public static string LeaseId(string caseId, int attempt) => $"{caseId}:{attempt}";
}
