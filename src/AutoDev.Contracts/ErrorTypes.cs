namespace AutoDev.Contracts;

/// <summary>
/// Application failure error types, exactly as the spec writes them (Sections 5.4, 10.3 and 10.6). Activities throw
/// <c>ApplicationFailureException(message, errorType: ...)</c> with these names; messages carry type names only.
/// </summary>
public static class ErrorTypes
{
    // Chat (Section 10.6, chat post or update; gate card delivery)
    public const string ChatAuth = "ChatAuth";
    public const string ChannelNotFound = "ChannelNotFound";
    public const string ChannelArchived = "ChannelArchived";
    public const string NotInChannel = "NotInChannel";
    public const string MessageNotFound = "MessageNotFound";
    public const string DlpBlocked = "DlpBlocked";

    // Jira
    public const string JiraBadRequest = "JiraBadRequest";
    public const string JiraAuth = "JiraAuth";
    public const string JiraNotFound = "JiraNotFound";

    // GitHub
    public const string GitHubAuth = "GitHubAuth";
    public const string GitHubNotFound = "GitHubNotFound";
    /// <summary>422 other than "already exists", which counts as success.</summary>
    public const string GitHubUnprocessable = "GitHubUnprocessable";
    /// <summary>Publish: the PR head tree is not the base tree plus the changeset. Never force-push.</summary>
    public const string HeadMismatch = "HeadMismatch";
    /// <summary>The repo lease expired before the push (Section 10.2: re-checked before each push). Non-retryable.</summary>
    public const string LeaseExpired = "LeaseExpired";

    // Artifact I/O
    public const string HashMismatch = "HashMismatch";

    // LLM steps and the harness (Sections 10.3 and 10.6)
    public const string Refused = "Refused";
    public const string BadRequest = "BadRequest";
    public const string SchemaInvalid = "SchemaInvalid";
    /// <summary>Spend-limit 429 (<c>enforced_spend_limit_reached</c>): non-retryable, parks the case, pages on-call.</summary>
    public const string SpendLimit = "SpendLimit";
    /// <summary>Ordinary 429: retryable with next retry delay = max(retry-after, 30 s).</summary>
    public const string RateLimited = "RateLimited";
    /// <summary>Per-case cap reached at reservation.</summary>
    public const string BudgetExceeded = "BudgetExceeded";
    /// <summary>Tenant daily budget exhausted for the lane.</summary>
    public const string BudgetPaused = "BudgetPaused";
    public const string KillSwitchEngaged = "KillSwitchEngaged";
    /// <summary>The per-model breaker is open (Section 10.7).</summary>
    public const string LlmUnavailable = "LlmUnavailable";

    // Anthropic 4xx: the error type is the Anthropic4xxException subclass name (Section 10.3, Anthropic 13.12.0).
    public const string AnthropicUnauthorized = "AnthropicUnauthorizedException";
    public const string AnthropicForbidden = "AnthropicForbiddenException";
    public const string AnthropicNotFound = "AnthropicNotFoundException";
    public const string AnthropicContentTooLarge = "AnthropicContentTooLargeException";
    public const string AnthropicUnprocessableEntity = "AnthropicUnprocessableEntityException";

    // Agent runs (Section 10.6); budget exhaustion and injection_suspected are result values, not errors.
    public const string PolicyViolation = "PolicyViolation";
    /// <summary>The model ended without calling its <c>submit_*</c> tool after the system nudge (Section 5.1).</summary>
    public const string NoFinish = "NoFinish";
    /// <summary>Above 600K context tokens; the next attempt starts fresh from hand-off notes (Section 5.1).</summary>
    public const string ContextExhausted = "ContextExhausted";
    /// <summary>
    /// A newer activity attempt owns the agent run (<c>sandboxd</c> FAILED_PRECONDITION or a lost checkpoint If-Match,
    /// Section 5.4). Non-retryable: Temporal discards this attempt's result anyway.
    /// </summary>
    public const string StaleAttempt = "StaleAttempt";

    // Sandbox. Section 10.6 names only ImageNotAllowlisted; the others are AutoDev names for the acquire steps of Section 5.4.
    public const string ImageNotAllowlisted = "ImageNotAllowlisted";
    /// <summary>A stored workspace patch does not apply on its base SHA. Non-retryable: a retry cannot help.</summary>
    public const string PatchConflict = "PatchConflict";
    /// <summary>The patch artifact's type carries no workspace patch. Non-retryable.</summary>
    public const string UnsupportedPatch = "UnsupportedPatch";
    /// <summary><c>dotnet restore</c> against the package mirror failed. Retryable: the mirror may be unavailable.</summary>
    public const string RestoreFailed = "RestoreFailed";
    /// <summary>Deny-all egress did not take effect in time; the pod is destroyed first. Retryable.</summary>
    public const string EgressNotLocked = "EgressNotLocked";
    /// <summary>The bundle or workspace did not materialize at the pinned SHA. Retryable.</summary>
    public const string MaterializeFailed = "MaterializeFailed";

    // FinOps (Section 10.10; the Admin API key is used only by autodev-finops)
    /// <summary>The Admin API rejected the key (401 or 403). Non-retryable: rotate or fix the key.</summary>
    public const string AdminAuth = "AdminAuth";
    /// <summary>The cost report request was rejected (400 or 404). Non-retryable.</summary>
    public const string CostReportBadRequest = "CostReportBadRequest";

    // Redaction fails closed when a detector is down (Section 2.3 row 5).
    public const string RedactionUnavailable = "RedactionUnavailable";

    /// <summary>Every error type above.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        ChatAuth, ChannelNotFound, ChannelArchived, NotInChannel, MessageNotFound, DlpBlocked,
        JiraBadRequest, JiraAuth, JiraNotFound,
        GitHubAuth, GitHubNotFound, GitHubUnprocessable, HeadMismatch, LeaseExpired,
        HashMismatch,
        Refused, BadRequest, SchemaInvalid, SpendLimit, RateLimited, BudgetExceeded, BudgetPaused, KillSwitchEngaged, LlmUnavailable,
        AnthropicUnauthorized, AnthropicForbidden, AnthropicNotFound, AnthropicContentTooLarge, AnthropicUnprocessableEntity,
        PolicyViolation, NoFinish, ContextExhausted, StaleAttempt,
        ImageNotAllowlisted, PatchConflict, UnsupportedPatch, RestoreFailed, EgressNotLocked, MaterializeFailed,
        AdminAuth, CostReportBadRequest,
        RedactionUnavailable,
    ];
}
