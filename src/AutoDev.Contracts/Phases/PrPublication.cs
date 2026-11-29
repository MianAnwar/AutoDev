using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Phases;

/// <summary>Variants of <see cref="PrPublication"/>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PublishOutcomeKind>))]
public enum PublishOutcomeKind
{
    /// <summary>A new draft PR opened: the point of no return into InReview.</summary>
    Opened,
    /// <summary>The case's existing PR was updated (later plan version, revision or CI repair).</summary>
    Updated,
    /// <summary>The head tree did not equal base plus changeset; re-implement on the current head, never force-push.</summary>
    HeadMismatch,
    /// <summary>The changeset conflicts with the current base.</summary>
    BaseConflict,
    /// <summary>Outbound DLP blocked the PR text or commit: Parked for privacy review.</summary>
    DlpBlocked,
    Incomplete,
}

/// <summary><c>PrPublication{pr, branch, headSha, supersedes?}</c> (spec Section 4.2).</summary>
public sealed record PrPublication
{
    public required PublishOutcomeKind Kind { get; init; }

    public PrRef? Pr { get; init; }

    /// <summary><c>autodev/{caseId}/v{planVersion}</c> on the bot-org fork.</summary>
    public string? Branch { get; init; }

    public string? HeadSha { get; init; }

    /// <summary>The superseded PR, closed with a link, when the existing one could not be updated.</summary>
    public PrRef? Supersedes { get; init; }

    /// <summary>The <c>pr.publication</c> artifact.</summary>
    public ArtifactRef? PublicationRef { get; init; }

    public ArtifactRef? NarrativeRef { get; init; }

    public IReadOnlyList<ArtifactRef> PartialRefs { get; init; } = [];

    public decimal SpentUsd { get; init; }
}
