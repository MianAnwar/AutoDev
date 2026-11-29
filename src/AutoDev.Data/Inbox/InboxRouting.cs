using System.Text.Json;
using System.Text.Json.Serialization;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;

namespace AutoDev.Data.Inbox;

/// <summary>
/// The schema of <c>inbox_events.routing</c> (spec Sections 3.1 and 9.4): IDs, kinds and digests only, never message text.
/// Ingress writes it; the dispatcher's InboxRelay reads it. The minted actor token is not part of it: it lives in the row's
/// own short-lived column (<see cref="InboxRow.ActorToken"/>).
/// </summary>
public sealed record InboxRouting
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
    };

    /// <summary>An <see cref="InboxRoutingKinds"/> value.</summary>
    public required string Kind { get; init; }

    // Chat
    public ChatPlatform? Platform { get; init; }

    /// <summary>The Slack workspace ID or the Teams tenant ID.</summary>
    public string? Workspace { get; init; }

    /// <summary>The Slack channel ID or the Teams conversation ID (without <c>;messageid=</c>).</summary>
    public string? Channel { get; init; }

    /// <summary>The thread root: Slack <c>thread_ts</c> (or <c>ts</c> for a root message) or the Teams root activity ID.</summary>
    public string? Thread { get; init; }

    /// <summary>This message's Slack <c>ts</c> or Teams activity ID (for a click: the card copy's).</summary>
    public string? MessageId { get; init; }

    /// <summary>The sender: a Slack user ID, or an Entra object ID for Teams (<c>from.aadObjectId</c>).</summary>
    public string? SenderId { get; init; }

    /// <summary>The command word recognised after the @AutoDev mention (<c>new</c>, <c>human</c>, <c>cancel</c>, <c>reopen</c>), if any.</summary>
    public string? Command { get; init; }

    // Gate clicks
    public GateCardAction? Card { get; init; }

    /// <summary>The signer's rejection code when no token was minted.</summary>
    public string? SignerRejection { get; init; }

    /// <summary>The raw body carries a typed comment (Slack modal submission): the row itself becomes the decision's comment ref.</summary>
    public bool HasComment { get; init; }

    // GitHub hints
    public string? GitHubEvent { get; init; }
    public string? GitHubAction { get; init; }

    /// <summary><c>owner/name</c>.</summary>
    public string? Repo { get; init; }
    public int? PrNumber { get; init; }
    public string? HeadSha { get; init; }
    public string? HeadRef { get; init; }
    public long? CommentId { get; init; }
    public string? SenderLogin { get; init; }
    public long? RunId { get; init; }
    public string? WorkflowName { get; init; }
    public string? Conclusion { get; init; }
    public bool Merged { get; init; }

    /// <summary>The JSON stored in the inbox row.</summary>
    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>Parses a stored routing document.</summary>
    public static InboxRouting FromJson(string json) =>
        JsonSerializer.Deserialize<InboxRouting>(json, Json) ?? throw new JsonException("Empty inbox routing");
}

/// <summary>Inbox routing kinds.</summary>
public static class InboxRoutingKinds
{
    /// <summary>An @AutoDev mention in Slack or Teams: <c>RegisterMessage</c> (update-with-start).</summary>
    public const string ChatMessage = "chat.message";

    /// <summary>A gate card click or comment-modal submission: <c>SubmitDecision</c>.</summary>
    public const string GateDecision = "gate.decision";

    /// <summary>A pull request, review or comment webhook: signed <c>PrEvent</c> hint.</summary>
    public const string GitHubPr = "github.pr";

    /// <summary>A check suite or workflow run webhook: signed <c>CiEvent</c> hint.</summary>
    public const string GitHubCi = "github.ci";

    /// <summary>A written reason typed in the portal: referenced by a decision or command, nothing to relay.</summary>
    public const string PortalText = "portal.text";
}
