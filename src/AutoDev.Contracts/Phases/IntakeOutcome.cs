using System.Text.Json.Serialization;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Phases;

/// <summary>Variants of <see cref="IntakeOutcome"/> (spec Section 4.2).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<IntakeOutcomeKind>))]
public enum IntakeOutcomeKind
{
    Ready,
    NeedsClarification,
    Duplicate,
    OutOfScope,
    Incomplete,
}

/// <summary>
/// <c>IntakeOutcome{Ready(kind, securitySensitive) or NeedsClarification or Duplicate or OutOfScope or Incomplete;
/// briefRef, questionsRef, routingRef}</c>. A business outcome returned as a value, never thrown.
/// </summary>
public sealed record IntakeOutcome
{
    public required IntakeOutcomeKind Kind { get; init; }

    /// <summary>Ready: bug, feature, question or other (question and other route to OutOfScope).</summary>
    public CaseKind? CaseKind { get; init; }

    public bool SecuritySensitive { get; init; }

    public ArtifactRef? BriefRef { get; init; }

    public ArtifactRef? QuestionsRef { get; init; }

    /// <summary>The <c>policy.routing</c> artifact.</summary>
    public ArtifactRef? RoutingRef { get; init; }

    /// <summary>The routing facts the case needs without reading the artifact.</summary>
    public RoutingDecision? Routing { get; init; }

    public ArtifactRef? DuplicateVerdictRef { get; init; }

    /// <summary>Duplicate: the existing case or Jira issue.</summary>
    public string? DuplicateOf { get; init; }

    public double DuplicateConfidence { get; init; }

    /// <summary>OutOfScope: a stable reason code (repo not allowlisted, divested LOB, not a software change).</summary>
    public string? OutOfScopeReason { get; init; }

    public ArtifactRef? SafetyFlagsRef { get; init; }

    public ArtifactRef? QuarantineRef { get; init; }

    /// <summary>An injection flag raises the tier by one and requires approver acknowledgement.</summary>
    public bool InjectionFlagged { get; init; }

    /// <summary>PHI was found: the case sends a private notice and opens a privacy ticket.</summary>
    public bool PhiFound { get; init; }

    /// <summary>A secret was found: SEC rotation ticket plus the private notice.</summary>
    public bool SecretFound { get; init; }

    public IReadOnlyList<ArtifactRef> PartialRefs { get; init; } = [];

    public decimal SpentUsd { get; init; }

    public static IntakeOutcome Ready(CaseKind kind, bool securitySensitive, ArtifactRef brief, ArtifactRef routingRef, RoutingDecision routing) =>
        new() { Kind = IntakeOutcomeKind.Ready, CaseKind = kind, SecuritySensitive = securitySensitive, BriefRef = brief, RoutingRef = routingRef, Routing = routing };

    public static IntakeOutcome NeedsClarification(ArtifactRef questions) =>
        new() { Kind = IntakeOutcomeKind.NeedsClarification, QuestionsRef = questions };

    public static IntakeOutcome Duplicate(ArtifactRef verdict, string duplicateOf, double confidence) =>
        new() { Kind = IntakeOutcomeKind.Duplicate, DuplicateVerdictRef = verdict, DuplicateOf = duplicateOf, DuplicateConfidence = confidence };

    public static IntakeOutcome OutOfScope(string reasonCode, ArtifactRef? routingRef = null) =>
        new() { Kind = IntakeOutcomeKind.OutOfScope, OutOfScopeReason = reasonCode, RoutingRef = routingRef };

    public static IntakeOutcome Incomplete(IReadOnlyList<ArtifactRef> partialRefs) =>
        new() { Kind = IntakeOutcomeKind.Incomplete, PartialRefs = partialRefs };
}
