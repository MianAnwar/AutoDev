using System.Text.Json.Serialization;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Model;

// Request and response records of the agent activities (spec Sections 5.3 to 5.5).
namespace AutoDev.Contracts.Activities;

/// <summary>Hard per-run caps, checked before every turn against projected values (Section 5.3).</summary>
/// <param name="InputTokens">Cumulative input including cache writes and reads (the span value <c>gen_ai.usage.input_tokens</c>).</param>
public sealed record AgentBudget(int ToolCalls, long InputTokens, TimeSpan WallClock, decimal Usd);

/// <summary>
/// Input of <c>Run{Agent}Agent</c>. Resume: a retried attempt reads the heartbeat checkpoint, rebuilds the sandbox from
/// the base SHA plus the workspace patch, restores counters (including wall clock) and re-sends the byte-identical transcript.
/// </summary>
public sealed record AgentRunInput
{
    /// <summary><c>ar_{ULID}</c>: keys transcripts, checkpoints and the <c>sandboxd</c> token.</summary>
    public required string AgentRunId { get; init; }

    public required AgentKind Agent { get; init; }

    public required ArtifactScope Scope { get; init; }

    public required Effort Effort { get; init; }

    public required IReadOnlyList<ArtifactRef> Inputs { get; init; }

    public required ArtifactRef ConfigSnapshot { get; init; }

    public required RepoPin Pin { get; init; }

    public required SandboxLease Sandbox { get; init; }

    public required AgentBudget Budget { get; init; }

    /// <summary>Feedback for a retry: <c>verify.report</c>, <c>review.findings</c>, <c>revision.request</c>, CI logs.</summary>
    public IReadOnlyList<ArtifactRef> Feedback { get; init; } = [];

    /// <summary>Hand-off notes from the previous attempt (at most 2,000 characters, screened).</summary>
    public ArtifactRef? HandoffNotesRef { get; init; }

    /// <summary>Implementer: the approved scope (explicit file list) plus tests.</summary>
    public IReadOnlyList<string> ApprovedScope { get; init; } = [];

    public IReadOnlyList<string> NewFiles { get; init; } = [];

    public IReadOnlyList<string> PlannedDependencies { get; init; } = [];

    /// <summary>Implementer: the approved tier, which sets the diff cap.</summary>
    public RiskTier? ApprovedTier { get; init; }
}

/// <summary>How an agent run ended. Budget stops and suspected injection are results, not errors.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AgentRunStatus>))]
public enum AgentRunStatus
{
    /// <summary>Localized, analyzed, reproduced or done.</summary>
    Completed,
    NotLocalized,
    NotReproduced,
    Incomplete,
    BudgetExhausted,
    /// <summary>5 PEP denials, or the model reported it; Escalated with SEC consulted.</summary>
    InjectionSuspected,
    ScopeChangeRequested,
    /// <summary>The no-progress detector fired.</summary>
    Blocked,
    Refused,
}

/// <summary>Result of <c>Run{Agent}Agent</c>.</summary>
public sealed record AgentRunResult
{
    public required AgentRunStatus Status { get; init; }

    /// <summary>The submitted artifact: <c>investigation.report</c>, <c>impact.analysis</c>, <c>repro.patch</c> or <c>impl.changeset</c>.</summary>
    public ArtifactRef? OutputRef { get; init; }

    /// <summary>Implementer: <c>impl.result</c>.</summary>
    public ArtifactRef? ResultRef { get; init; }

    /// <summary>The last transcript segment; <see cref="TranscriptSegments"/> lists all of them.</summary>
    public ArtifactRef? TranscriptRef { get; init; }

    /// <summary>Every <c>agent.transcript</c> segment of the run, in order (append-only, hash-chained).</summary>
    public IReadOnlyList<ArtifactRef> TranscriptSegments { get; init; } = [];

    /// <summary>
    /// The sandbox lease the run ended on. It differs from the input's when a retried attempt re-acquired its sandbox
    /// (<see cref="SandboxReacquireRequest"/>), so <c>ExtractChangeset</c> and <c>ReleaseSandbox</c> must use this one.
    /// </summary>
    public SandboxLease? Sandbox { get; init; }

    public ArtifactRef? CheckpointRef { get; init; }

    public ArtifactRef? HandoffNotesRef { get; init; }

    public AgentBudgetStop? BudgetStop { get; init; }

    public int Turns { get; init; }

    public int ToolCalls { get; init; }

    public int PolicyDenials { get; init; }

    public decimal CostUsd { get; init; }

    public IReadOnlyList<string> RequestedScopePaths { get; init; } = [];

    /// <summary>
    /// Reproducer: the fully qualified names of the tests <c>submit_repro</c> named, passed on as
    /// <see cref="ReproConfirmRequest.ReproTestNames"/>. Model-chosen identifiers: <c>ConfirmRepro</c> validates them before
    /// using them in a test filter.
    /// </summary>
    public IReadOnlyList<string> ReproTestNames { get; init; } = [];

    public string? RefusalCategory { get; init; }
}
