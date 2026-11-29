using AutoDev.Contracts;
using AutoDev.Contracts.Activities;

namespace AutoDev.Agents.Harness;

/// <summary>
/// The <c>agent.checkpoint</c> body (spec Section 5.4 step 8): transcript segments and hash, the workspace patch (as an
/// <c>agent.workspace_patch</c> artifact), counters (elapsed wall clock included), served model, the sandbox lease the
/// run is on, plus harness state a resume needs.
/// </summary>
public sealed record CheckpointDocument
{
    public required string AgentRunId { get; init; }

    public required int Attempt { get; init; }

    public required int Turn { get; init; }

    public required IReadOnlyList<ArtifactRef> TranscriptSegments { get; init; }

    public required string TranscriptChainSha256 { get; init; }

    public required int MessageCount { get; init; }

    public required AgentCounters Counters { get; init; }

    public required string ServedModel { get; init; }

    /// <summary>
    /// The <c>git diff --binary</c> workspace patch (<c>agent.workspace_patch</c>); a retried attempt's sandbox is rebuilt
    /// from the base SHA plus this. Null while the workspace is unchanged.
    /// </summary>
    public ArtifactRef? PatchRef { get; init; }

    /// <summary>The lease this checkpoint's attempt used; a retried attempt re-acquires from it. Null: the input's lease.</summary>
    public SandboxLease? Sandbox { get; init; }

    public IReadOnlyList<EvidenceRecord> Evidence { get; init; } = [];

    public IReadOnlyList<string> DenialReasons { get; init; } = [];

    public bool FinishNudged { get; init; }

    public bool BudgetNudged { get; init; }

    public NoProgressDetector NoProgress { get; init; } = new();

    /// <summary>Screened hand-off notes (at most 2,000 characters) for the next attempt.</summary>
    public string HandoffNotes { get; init; } = "";
}
