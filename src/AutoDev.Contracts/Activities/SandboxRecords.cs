using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Model;

// Request and response records of ISandboxActivities and IVerifyActivities (spec Sections 2.3 rows 12 to 17 and 26,
// 3.1, 5.3, 10.6). Pods are single-use; the repo arrives as a git bundle; no token ever enters a pod.
namespace AutoDev.Contracts.Activities;

/// <summary>Input of <c>AcquireSandbox</c>: materialize the bundle at the pinned SHA, restore against the mirror, lock egress.</summary>
/// <param name="RunId">The <c>agentRunId</c>, or a verification run ID.</param>
/// <param name="Attempt">The activity attempt that will use the pod; <c>sandboxd</c> rejects older attempts.</param>
/// <param name="PatchRef">A stored patch to apply on top of the base SHA (resume, or the next attempt): an
/// <c>agent.workspace_patch</c>, <c>repro.patch</c> or <c>impl.changeset</c>.</param>
/// <param name="AllowMirrorEgress">Implementer only, when the approved plan lists new dependencies.</param>
public sealed record SandboxRequest(
    ArtifactScope Scope,
    string RunId,
    int Attempt,
    SandboxMode Mode,
    RepoPin Pin,
    ArtifactRef? PatchRef = null,
    bool AllowMirrorEgress = false)
{
    /// <summary>
    /// Writable pods: the repo-relative globs the pod lets the agent write (Section 5.3: the approved scope plus tests).
    /// Empty means the mode's default.
    /// </summary>
    public IReadOnlyList<string> WritableScope { get; init; } = [];
}

/// <summary>
/// A leased sandbox. The per-run token is not here: runner and controller derive it with <c>SandboxRunTokens</c>, so it
/// never enters Temporal history.
/// </summary>
/// <param name="Endpoint">The pod's <c>sandboxd</c> gRPC address (mTLS).</param>
public sealed record SandboxLease(string SandboxId, string Endpoint, SandboxMode Mode, string RunId, int Attempt, DateTimeOffset ExpiresAt, string ImageDigest);

/// <summary>Input of <c>ReleaseSandbox</c>: destroys one sandbox, or every sandbox of the case when <paramref name="SandboxId"/> is null.</summary>
public sealed record SandboxReleaseRequest(string Tenant, string CaseId, string? SandboxId = null);

/// <summary>Input of <c>PinRepo</c>: the base branch comes only from the service catalog.</summary>
public sealed record PinRepoRequest(ArtifactScope Scope, RepoId Repo, string BaseBranch);

/// <summary>Input of <c>BuildRepoMap</c> (<c>repo.map</c>, cached per SHA).</summary>
public sealed record RepoMapRequest(ArtifactScope Scope, RepoPin Pin);

/// <summary>Input of <c>ValidateEvidence</c>: line ranges exist at the SHA and quote hashes match.</summary>
public sealed record EvidenceValidationRequest(ArtifactScope Scope, RepoPin Pin, ArtifactRef ReportRef);

/// <summary>Result of <c>ValidateEvidence</c> (<c>investigation.validation</c>). None valid: re-run once, then escalate.</summary>
public sealed record EvidenceValidation(int ValidCount, int DroppedCount, ArtifactRef ValidationRef);

/// <summary>Input of <c>ExtractChangeset</c>: hardened <c>git diff --no-ext-diff --no-textconv --binary</c> in the pod.</summary>
public sealed record ChangesetExtractionRequest(ArtifactScope Scope, SandboxLease Sandbox);

/// <summary>Result of <c>ExtractChangeset</c> (<c>impl.changeset</c>; never taken from model text).</summary>
public sealed record ChangesetExtraction(ArtifactRef ChangesetRef, int FilesChanged, int DiffLines);

/// <summary>Input of <c>ConfirmRepro</c>: re-runs the repro test in a fresh sandbox at the base SHA.</summary>
public sealed record ReproConfirmRequest(ArtifactScope Scope, RepoPin Pin, ArtifactRef ReproPatchRef, int Runs = 3)
{
    /// <summary>
    /// The fully qualified names of the tests the Reproducer submitted (<c>submit_repro</c>), so the run filters on them
    /// instead of guessing from the patch. Empty: derive them from the patch.
    /// </summary>
    public IReadOnlyList<string> ReproTestNames { get; init; } = [];
}

/// <summary>Result of <c>ConfirmRepro</c> (<c>repro.result</c>): must fail 3 of 3 runs on base by assertion, else unverified.</summary>
public sealed record ReproConfirmation(ReproStatus Status, int Runs, int FailedRuns, bool FailedByAssertion, ArtifactRef ResultRef);

/// <summary>
/// Input of <c>RunVerification</c>: build and tests in a fresh sandbox with the base SHA's build-infrastructure files,
/// failing if the changeset differs from them.
/// </summary>
public sealed record VerificationRequest(ArtifactScope Scope, RepoPin Pin, ArtifactRef ChangesetRef, ArtifactRef? ReproPatchRef = null, ArtifactRef? ApprovedOptionRef = null);

/// <summary>Result of <c>RunVerification</c> (<c>verify.report</c> plus TRX, SARIF and logs). Test failures are results.</summary>
/// <param name="FailToPass">The repro test failed on base and passes with the change.</param>
/// <param name="UnlistedAssertionChanges">Modified pre-existing assertions not listed in <c>expectedTestChanges[]</c>: a ScopeViolation.</param>
public sealed record VerificationResult(
    bool BuildPassed,
    bool TestsPassed,
    int TestsTotal,
    int TestsFailed,
    bool FailToPass,
    bool BuildInfraChanged,
    int ChangedAssertionCount,
    int UnlistedAssertionChanges,
    ArtifactRef ReportRef,
    IReadOnlyList<ArtifactRef> Attachments);

/// <summary>
/// The sandbox controller's internal attempt API (spec Section 5.4 Resume: a new activity attempt rebuilds the sandbox
/// from the base SHA plus the workspace patch). The Hosts.Workers sandbox role serves it over mTLS, and only the agent
/// runner's identity may call it. The Local and in-memory paths apply the same rules in process.
/// </summary>
public static class SandboxAttemptApi
{
    /// <summary>The route of <see cref="SandboxReacquireRequest"/> (<c>POST</c>).</summary>
    public const string ReacquirePath = "/internal/sandboxes/reacquire";

    /// <summary>Refusal: the agent run ID does not match the previous lease.</summary>
    public const string RunMismatch = "run_mismatch";

    /// <summary>Refusal: the new attempt is not newer than the previous lease's (or than the controller's binding).</summary>
    public const string StaleAttempt = "stale_attempt";
}

/// <summary>
/// Request of <c>POST /internal/sandboxes/reacquire</c>: rebuild the agent run's sandbox for a retried attempt. The
/// controller re-runs the acquire steps for <see cref="ToSandboxRequest"/>, binds the new pod to
/// <paramref name="NewAttempt"/> and deletes the older attempts' pods. Idempotent for (run, attempt).
/// </summary>
/// <param name="PreviousLease">The lease the earlier attempt used (from the checkpoint or the activity input).</param>
/// <param name="NewAttempt">The current activity attempt; must be greater than the previous lease's.</param>
/// <param name="PatchRef">The checkpoint's <c>agent.workspace_patch</c>, applied on top of <paramref name="Pin"/>.</param>
public sealed record SandboxReacquireRequest(
    ArtifactScope Scope,
    string AgentRunId,
    SandboxLease PreviousLease,
    int NewAttempt,
    RepoPin Pin,
    ArtifactRef? PatchRef = null,
    bool AllowMirrorEgress = false)
{
    /// <summary>The writable scope of the rebuilt pod (see <see cref="SandboxRequest.WritableScope"/>).</summary>
    public IReadOnlyList<string> WritableScope { get; init; } = [];

    /// <summary>A <see cref="SandboxAttemptApi"/> refusal code, or null when the request may proceed.</summary>
    public string? Refusal() =>
        PreviousLease.RunId != AgentRunId ? SandboxAttemptApi.RunMismatch
        : NewAttempt <= PreviousLease.Attempt ? SandboxAttemptApi.StaleAttempt
        : null;

    /// <summary>The acquire request for the new attempt, in the previous lease's mode.</summary>
    public SandboxRequest ToSandboxRequest() =>
        new(Scope, AgentRunId, NewAttempt, PreviousLease.Mode, Pin, PatchRef, AllowMirrorEgress) { WritableScope = WritableScope };
}

/// <summary>Response of <c>POST /internal/sandboxes/reacquire</c>: the lease bound to the new attempt.</summary>
public sealed record SandboxReacquireResponse(SandboxLease Lease);
