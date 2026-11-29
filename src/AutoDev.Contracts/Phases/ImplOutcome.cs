using System.Text.Json.Serialization;
using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Phases;

/// <summary>Variants of <see cref="ImplOutcome"/> (spec Section 4.2).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ImplOutcomeKind>))]
public enum ImplOutcomeKind
{
    Done,
    ScopeChangeRequested,
    Blocked,
    BudgetExhausted,
    Refused,
    InjectionSuspected,
    Incomplete,
}

/// <summary>
/// <c>ImplOutcome{Done or ScopeChangeRequested or Blocked or BudgetExhausted or Refused or InjectionSuspected or
/// Incomplete; changesetRef}</c>. The changeset is extracted by <c>sandboxd</c>, never taken from model text.
/// </summary>
public sealed record ImplOutcome
{
    public required ImplOutcomeKind Kind { get; init; }

    public Effort? Effort { get; init; }

    /// <summary><c>impl.changeset</c>; also the stored patch the next attempt starts from.</summary>
    public ArtifactRef? ChangesetRef { get; init; }

    /// <summary><c>impl.result</c>.</summary>
    public ArtifactRef? ResultRef { get; init; }

    /// <summary>Hand-off notes (at most 2,000 characters, screened) for the next attempt.</summary>
    public ArtifactRef? HandoffNotesRef { get; init; }

    /// <summary>ScopeChangeRequested: the paths <c>request_scope_change</c> asked for.</summary>
    public IReadOnlyList<string> RequestedScopePaths { get; init; } = [];

    public string? ScopeChangeReasonCode { get; init; }

    /// <summary>BudgetExhausted: which cap stopped the run.</summary>
    public AgentBudgetStop? BudgetStop { get; init; }

    public int FilesChanged { get; init; }

    public int DiffLines { get; init; }

    public string? RefusalCategory { get; init; }

    public IReadOnlyList<ArtifactRef> PartialRefs { get; init; } = [];

    public decimal SpentUsd { get; init; }
}
