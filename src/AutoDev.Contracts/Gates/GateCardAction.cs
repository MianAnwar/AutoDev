using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;
using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Gates;

/// <summary>
/// The value a gate card button carries (spec Section 4.6 binding <c>{gateId, planVersion, planSha256, nonce}</c>, plus the
/// case ID and the decision): the Slack block action <c>value</c>, the Slack comment modal's <c>private_metadata</c>, or the
/// Teams <c>Action.Execute</c> <c>data</c>. Only IDs, digests and enums: never text.
/// The card renderer (<c>PostGateCard</c>) emits exactly this JSON with <see cref="ToJson"/>; ingress and the approval
/// signer parse it with <see cref="TryParse(string?, out GateCardAction?)"/>.
/// </summary>
public sealed record GateCardAction(
    [property: JsonPropertyName("caseId")] string CaseId,
    [property: JsonPropertyName("gateId")] string GateId,
    [property: JsonPropertyName("planVersion")] int PlanVersion,
    [property: JsonPropertyName("planSha256")] string PlanSha256,
    [property: JsonPropertyName("nonce")] string Nonce,
    [property: JsonPropertyName("decision")] DecisionKind Decision,
    [property: JsonPropertyName("option")] string? Option = null)
{
    /// <summary>Slack <c>action_id</c> prefix of AutoDev gate buttons.</summary>
    public const string SlackActionPrefix = "autodev.gate.";

    /// <summary>Slack <c>callback_id</c> of the comment modal opened for Request changes.</summary>
    public const string SlackCommentCallbackId = "autodev.gate.comment";

    /// <summary>Teams invoke name of <c>Action.Execute</c>.</summary>
    public const string TeamsInvokeName = "adaptiveCard/action";

    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>The card JSON.</summary>
    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>True when the gate ID is <c>case/{caseId}/gate/{n}</c> of this case and the binding fields are present.</summary>
    public bool IsWellFormed() =>
        WorkflowIds.TryParseCaseId(GateId, out string? gateCase) && gateCase == CaseId
        && GateId.StartsWith(WorkflowIds.Case(CaseId) + "/gate/", StringComparison.Ordinal)
        && PlanVersion >= 0 && !string.IsNullOrEmpty(Nonce) && PlanSha256 is not null;

    /// <summary>Parses card JSON; false when it is not a well-formed AutoDev card action.</summary>
    public static bool TryParse(string? json, [NotNullWhen(true)] out GateCardAction? action)
    {
        action = null;
        if (string.IsNullOrEmpty(json)) return false;
        try
        {
            action = JsonSerializer.Deserialize<GateCardAction>(json, Json);
        }
        catch (JsonException)
        {
            return false;
        }
        if (action is null || action.CaseId is null || action.GateId is null || action.Nonce is null || !action.IsWellFormed())
        {
            action = null;
            return false;
        }
        return true;
    }

    /// <summary>Parses a card object already inside a JSON document.</summary>
    public static bool TryParse(JsonElement element, [NotNullWhen(true)] out GateCardAction? action) =>
        TryParse(element.ValueKind == JsonValueKind.String ? element.GetString() : element.GetRawText(), out action);
}
