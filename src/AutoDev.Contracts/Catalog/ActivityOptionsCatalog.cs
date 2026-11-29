using AutoDev.Contracts.Model;
using Temporalio.Common;
using Temporalio.Workflows;

namespace AutoDev.Contracts.Catalog;

/// <summary>
/// Named activity options, exactly as spec Sections 10.6 and 11.3 give them. Each property returns a fresh instance, so
/// a workflow can narrow one (for example <see cref="WithinDeadline"/>) without touching shared state. Every option sets
/// <c>MaximumAttempts</c> or <c>ScheduleToCloseTimeout</c>, because an activity without either retries forever.
/// </summary>
public static class ActivityOptionsCatalog
{
    private static readonly string[] ChatNonRetryable =
        [ErrorTypes.ChatAuth, ErrorTypes.ChannelNotFound, ErrorTypes.ChannelArchived, ErrorTypes.NotInChannel, ErrorTypes.MessageNotFound, ErrorTypes.DlpBlocked];

    private static readonly string[] GitHubNonRetryable = [ErrorTypes.GitHubAuth, ErrorTypes.GitHubNotFound, ErrorTypes.GitHubUnprocessable];

    private static readonly string[] AgentNonRetryable =
        [ErrorTypes.PolicyViolation, ErrorTypes.KillSwitchEngaged, ErrorTypes.SpendLimit, ErrorTypes.BudgetPaused];

    private static readonly Dictionary<string, Func<ActivityOptions>> Factories = new(StringComparer.Ordinal)
    {
        [nameof(Integrations)] = () => Integrations,
        [nameof(Chat)] = () => Chat,
        [nameof(ChatDetached)] = () => ChatDetached,
        [nameof(GateCard)] = () => GateCard,
        [nameof(Jira)] = () => Jira,
        [nameof(GitHub)] = () => GitHub,
        [nameof(GitHubPublish)] = () => GitHubPublish,
        [nameof(LeaseRequest)] = () => LeaseRequest,
        [nameof(Redaction)] = () => Redaction,
        [nameof(ArtifactIo)] = () => ArtifactIo,
        [nameof(LlmStep)] = () => LlmStep,
        [nameof(InvestigatorAgent)] = () => InvestigatorAgent,
        [nameof(ImpactAnalystAgent)] = () => ImpactAnalystAgent,
        [nameof(ReproducerAgent)] = () => ReproducerAgent,
        [nameof(ImplementerAgent)] = () => ImplementerAgent,
        [nameof(SandboxAcquire)] = () => SandboxAcquire,
        [nameof(Sandbox)] = () => Sandbox,
        [nameof(RepoFetch)] = () => RepoFetch,
        [nameof(SandboxWork)] = () => SandboxWork,
        [nameof(ChangesetValidation)] = () => ChangesetValidation,
        [nameof(VerificationRun)] = () => VerificationRun,
        [nameof(FinOps)] = () => FinOps,
        [nameof(OpsBatch)] = () => OpsBatch,
    };

    /// <summary>
    /// Lease release, drift check and the other short integration calls (spec 11.3 <c>Opts.Integrations</c>; 10.6 row
    /// "Lease release, drift check and sandbox release"): 60 s, retry 2 s x2 up to 1 min, 10 attempts, 30 min overall.
    /// </summary>
    public static ActivityOptions Integrations => Build(TaskQueues.Integrations, TimeSpan.FromSeconds(60), TimeSpan.FromMinutes(30),
        Retry(TimeSpan.FromSeconds(2), TimeSpan.FromMinutes(1), 10));

    /// <summary>Best-effort chat posts and card edits: 30 s, 2 s x2 up to 1 min, 20 attempts, 1 h. Exhaustion sets <c>NotificationDebt</c>.</summary>
    public static ActivityOptions Chat => ChatOptions(null);

    /// <summary>Same as <see cref="Chat"/> with <c>CancellationToken.None</c>, so a closing card update still runs after a cancellation request.</summary>
    public static ActivityOptions ChatDetached => ChatOptions(CancellationToken.None);

    /// <summary>Gate card delivery: 30 s, 5 s x2 up to 5 min, unlimited attempts bounded by 24 h; only <c>ChatAuth</c> is final.</summary>
    public static ActivityOptions GateCard => Build(TaskQueues.Integrations, TimeSpan.FromSeconds(30), TimeSpan.FromHours(24),
        Retry(TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(5), 0, ErrorTypes.ChatAuth));

    /// <summary>Jira writes: 60 s, 5 s x2 up to 5 min, 10 attempts, 6 h. Never parks.</summary>
    public static ActivityOptions Jira => Build(TaskQueues.Integrations, TimeSpan.FromSeconds(60), TimeSpan.FromHours(6),
        Retry(TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(5), 10, ErrorTypes.JiraBadRequest, ErrorTypes.JiraAuth, ErrorTypes.JiraNotFound));

    /// <summary>
    /// GitHub after the PR exists (reviewers, comments, labels, <c>RequestCiRerun</c>) and <c>FetchPrState</c>
    /// (spec 11.3 <c>Opts.GitHub</c>): 60 s, 5 s x2 up to 5 min, 8 attempts, 2 h.
    /// </summary>
    public static ActivityOptions GitHub => Build(TaskQueues.GitHubWrite, TimeSpan.FromSeconds(60), TimeSpan.FromHours(2),
        Retry(TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(5), 8, GitHubNonRetryable));

    /// <summary>GitHub writes before the PR exists (branch, commit, draft PR): as <see cref="GitHub"/> plus <c>HeadMismatch</c>. Exhaustion parks.</summary>
    public static ActivityOptions GitHubPublish => Build(TaskQueues.GitHubWrite, TimeSpan.FromSeconds(60), TimeSpan.FromHours(2),
        Retry(TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(5), 8, [.. GitHubNonRetryable, ErrorTypes.HeadMismatch]));

    /// <summary><c>RequestRepoLease</c>: 30 s, 1 s x2 up to 30 s, 10 attempts, 10 min.</summary>
    public static ActivityOptions LeaseRequest => Build(TaskQueues.Integrations, TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(10),
        Retry(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(30), 10));

    /// <summary>Redaction and DLP: 2 min, 2 s x2 up to 30 s, 6 attempts, 15 min; no non-retryable types (never bypassed).</summary>
    public static ActivityOptions Redaction => Build(TaskQueues.Integrations, TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(15),
        Retry(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(30), 6));

    /// <summary>Artifact I/O: 30 s, 1 s x2 up to 30 s, 10 attempts, 10 min; <c>HashMismatch</c> is final.</summary>
    public static ActivityOptions ArtifactIo => Build(TaskQueues.Integrations, TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(10),
        Retry(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(30), 10, ErrorTypes.HashMismatch));

    /// <summary>
    /// LLM step: 10 min, 10 s x2 up to 5 min, 6 attempts (SDK <c>MaxRetries</c> 2 inside each), 45 min. A 429 sets the
    /// next retry delay to max(retry-after, 30 s).
    /// </summary>
    public static ActivityOptions LlmStep => Build(TaskQueues.Llm, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(45),
        Retry(TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(5), 6,
            ErrorTypes.Refused, ErrorTypes.BadRequest, ErrorTypes.SchemaInvalid, ErrorTypes.SpendLimit, ErrorTypes.BudgetExceeded,
            ErrorTypes.BudgetPaused, ErrorTypes.KillSwitchEngaged, ErrorTypes.AnthropicUnauthorized, ErrorTypes.AnthropicForbidden,
            ErrorTypes.AnthropicNotFound, ErrorTypes.AnthropicContentTooLarge, ErrorTypes.AnthropicUnprocessableEntity));

    /// <summary>Investigator: wall clock 25 min plus 10 = 35 min start-to-close, heartbeat 3 min, 30 s x2 up to 5 min, 3 attempts, 2 h.</summary>
    public static ActivityOptions InvestigatorAgent => AgentOptions(AgentKind.Investigator);

    /// <summary>ImpactAnalyst: as <see cref="InvestigatorAgent"/>.</summary>
    public static ActivityOptions ImpactAnalystAgent => AgentOptions(AgentKind.ImpactAnalyst);

    /// <summary>Reproducer: as <see cref="InvestigatorAgent"/>.</summary>
    public static ActivityOptions ReproducerAgent => AgentOptions(AgentKind.Reproducer);

    /// <summary>Implementer: wall clock 45 min plus 10 = 55 min start-to-close, on <c>autodev.agents.implement</c>.</summary>
    public static ActivityOptions ImplementerAgent => AgentOptions(AgentKind.Implementer);

    /// <summary>Sandbox acquire: 10 min, heartbeat 30 s, 10 s x2 up to 2 min, 5 attempts, 30 min; <c>ImageNotAllowlisted</c> is final.</summary>
    public static ActivityOptions SandboxAcquire => Build(TaskQueues.Sandbox, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(30),
        Retry(TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(2), 5, ErrorTypes.ImageNotAllowlisted), heartbeat: TimeSpan.FromSeconds(30));

    /// <summary><c>ReleaseSandbox</c> (spec 11.3 <c>Opts.Sandbox</c>): 60 s, 2 s x2 up to 1 min, 10 attempts, 30 min.</summary>
    public static ActivityOptions Sandbox => Build(TaskQueues.Sandbox, TimeSpan.FromSeconds(60), TimeSpan.FromMinutes(30),
        Retry(TimeSpan.FromSeconds(2), TimeSpan.FromMinutes(1), 10));

    /// <summary>
    /// <c>PinRepo</c> and <c>BuildRepoMap</c> in <c>repo-fetcher</c>. Section 10.6 gives no row; AutoDev uses the sandbox
    /// acquire class (10 min, heartbeat 1 min, 10 s x2 up to 2 min, 5 attempts, 30 min) so GitHub rate limits back off.
    /// </summary>
    public static ActivityOptions RepoFetch => Build(TaskQueues.Sandbox, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(30),
        Retry(TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(2), 5, ErrorTypes.GitHubAuth, ErrorTypes.GitHubNotFound), heartbeat: TimeSpan.FromMinutes(1));

    /// <summary>
    /// <c>ValidateEvidence</c> and <c>ExtractChangeset</c>. Section 10.6 gives no row; AutoDev uses 5 min, 2 s x2 up to
    /// 30 s, 6 attempts, 15 min.
    /// </summary>
    public static ActivityOptions SandboxWork => Build(TaskQueues.Sandbox, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15),
        Retry(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(30), 6));

    /// <summary>
    /// <c>ValidateChangeset</c> on <c>autodev.verify</c>: deterministic; rejections are results. Section 10.6 gives no row;
    /// AutoDev uses the redaction class (2 min, 2 s x2 up to 30 s, 6 attempts, 15 min).
    /// </summary>
    public static ActivityOptions ChangesetValidation => Build(TaskQueues.Verify, TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(15),
        Retry(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(30), 6));

    /// <summary>Verification run and <c>ConfirmRepro</c>: 60 min, heartbeat 1 min, 30 s x2 up to 5 min, 2 attempts (infrastructure only), 2 h.</summary>
    public static ActivityOptions VerificationRun => Build(TaskQueues.Verify, TimeSpan.FromMinutes(60), TimeSpan.FromHours(2),
        Retry(TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(5), 2), heartbeat: TimeSpan.FromMinutes(1));

    /// <summary>FinOps (Section 10.6 gives no row): 5 min, 30 s x2 up to 5 min, 5 attempts, 1 h.</summary>
    public static ActivityOptions FinOps => Build(TaskQueues.FinOps, TimeSpan.FromMinutes(5), TimeSpan.FromHours(1),
        Retry(TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(5), 5));

    /// <summary>Batch work of the operations workflows (no Section 10.6 row): 30 min, heartbeat 2 min, 30 s x2 up to 5 min, 3 attempts, 2 h.</summary>
    public static ActivityOptions OpsBatch => Build(TaskQueues.Integrations, TimeSpan.FromMinutes(30), TimeSpan.FromHours(2),
        Retry(TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(5), 3), heartbeat: TimeSpan.FromMinutes(2));

    /// <summary>All option names.</summary>
    public static IReadOnlyCollection<string> Names => Factories.Keys;

    /// <summary>A fresh instance of the named options.</summary>
    public static ActivityOptions For(string optionsName) =>
        Factories.TryGetValue(optionsName, out Func<ActivityOptions>? factory) ? factory() : throw new ArgumentException($"Unknown options {optionsName}", nameof(optionsName));

    /// <summary>The options for an agent's run activity.</summary>
    public static ActivityOptions ForAgent(AgentKind agent) => AgentOptions(agent);

    /// <summary>
    /// A copy whose schedule-to-close is at most <paramref name="remaining"/>, the time left before the phase soft deadline
    /// (Section 4.2). Start-to-close and heartbeat are capped to it as well.
    /// </summary>
    public static ActivityOptions WithinDeadline(this ActivityOptions options, TimeSpan remaining)
    {
        if (remaining <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(remaining), "The soft deadline has passed");
        var copy = (ActivityOptions)options.Clone();
        copy.ScheduleToCloseTimeout = Min(copy.ScheduleToCloseTimeout, remaining);
        copy.StartToCloseTimeout = Min(copy.StartToCloseTimeout, remaining);
        if (copy.HeartbeatTimeout is { } heartbeat && heartbeat > remaining) copy.HeartbeatTimeout = remaining;
        return copy;
    }

    /// <summary>A copy with a fairness key of <c>{tenant}/{lob}</c> (Section 10.2: Task Queue Priority and Fairness).</summary>
    public static ActivityOptions WithFairness(this ActivityOptions options, string tenant, string? lob)
    {
        var copy = (ActivityOptions)options.Clone();
        copy.Priority = new Priority(options.Priority?.PriorityKey, lob is null ? tenant : $"{tenant}/{lob}", options.Priority?.FairnessWeight);
        return copy;
    }

    private static ActivityOptions ChatOptions(CancellationToken? token)
    {
        ActivityOptions options = Build(TaskQueues.Integrations, TimeSpan.FromSeconds(30), TimeSpan.FromHours(1),
            Retry(TimeSpan.FromSeconds(2), TimeSpan.FromMinutes(1), 20, ChatNonRetryable));
        options.CancellationToken = token;                                  // null = the workflow's own token
        return options;
    }

    private static ActivityOptions AgentOptions(AgentKind agent)
    {
        AgentDefinition definition = AgentCatalog.Get(agent);
        return Build(definition.TaskQueue, definition.Budget.WallClock + TimeSpan.FromMinutes(10), TimeSpan.FromHours(2),
            Retry(TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(5), 3, AgentNonRetryable), heartbeat: TimeSpan.FromMinutes(3));
    }

    private static ActivityOptions Build(string queue, TimeSpan startToClose, TimeSpan scheduleToClose, RetryPolicy retry, TimeSpan? heartbeat = null) => new()
    {
        TaskQueue = queue,
        StartToCloseTimeout = startToClose,
        ScheduleToCloseTimeout = scheduleToClose,
        HeartbeatTimeout = heartbeat,
        RetryPolicy = retry,
    };

    private static RetryPolicy Retry(TimeSpan initial, TimeSpan maximum, int maximumAttempts, params string[] nonRetryable) => new()
    {
        InitialInterval = initial,
        BackoffCoefficient = 2,
        MaximumInterval = maximum,
        MaximumAttempts = maximumAttempts,
        NonRetryableErrorTypes = nonRetryable.Length == 0 ? null : nonRetryable,
    };

    private static TimeSpan Min(TimeSpan? current, TimeSpan limit) => current is { } value && value < limit ? value : limit;
}
