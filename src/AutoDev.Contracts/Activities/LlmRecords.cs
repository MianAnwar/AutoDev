using System.Text.Json.Serialization;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Model;

// Request and response records of ILlmStepActivities (spec Sections 5.1, 5.2 and 11.4).
namespace AutoDev.Contracts.Activities;

/// <summary>
/// Input of <c>RunLlmStep</c>. The output is persisted under <see cref="IdempotencyKey"/> before the activity returns,
/// so a retry after success returns the stored artifact and spends no tokens.
/// </summary>
/// <param name="Step">An <c>LlmStepIds</c> value.</param>
/// <param name="StepVersion">The step bundle version in <c>autodev-config</c>.</param>
/// <param name="InputSha256"><c>IdempotencyKeys.InputSha256(Inputs)</c>.</param>
public sealed record LlmStepInput(
    ArtifactScope Scope,
    PhaseKind Phase,
    int Attempt,
    string Step,
    string StepVersion,
    string InputSha256,
    IReadOnlyList<ArtifactRef> Inputs,
    ArtifactRef ConfigSnapshot)
{
    /// <summary>The case ID.</summary>
    [JsonIgnore]
    public string CaseId => Scope.CaseId;

    /// <summary><c>a{n}</c> or <c>v{n}</c>.</summary>
    [JsonIgnore]
    public string AttemptLabel => Scope.AttemptLabel;

    /// <summary><c>{caseId}:{phase}:a{attempt}:{step}:{inputSha256}</c>.</summary>
    public string IdempotencyKey() => IdempotencyKeys.LlmStep(Scope.CaseId, Phase, Attempt, Step, InputSha256);

    /// <summary><c>gen_ai.conversation.id</c>.</summary>
    public string ConversationId() => Identifiers.ConversationId(Scope.CaseId, Phase, Scope.AttemptLabel, Step);
}

/// <summary>Whether the step produced output or refused.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<LlmStepStatus>))]
public enum LlmStepStatus
{
    Ok,
    /// <summary><c>StopReason == "refusal"</c>: a typed outcome that routes to a human, never retried.</summary>
    Refused,
}

/// <summary>Result of <c>RunLlmStep</c>.</summary>
/// <param name="Output">The primary artifact (for example <c>plan.options</c>), or the refusal record.</param>
/// <param name="SecondaryOutputs">Extra artifacts (for example <c>intake.quarantine</c> next to <c>intake.safety_flags</c>).</param>
/// <param name="FromStore">True when an earlier successful attempt was returned without a model call.</param>
public sealed record LlmStepResult(
    LlmStepStatus Status,
    ArtifactRef? Output,
    IReadOnlyList<ArtifactRef> SecondaryOutputs,
    decimal CostUsd,
    long CacheReadTokens,
    bool FromStore = false,
    string? RefusalCategory = null);
