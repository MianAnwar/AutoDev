namespace AutoDev.Workflows.Cases;

/// <summary>Loop bounds and timers of spec Sections 4.4, 4.5, 4.6 and 10.2.</summary>
public static class CaseLimits
{
    /// <summary>Clarification rounds; a fourth NeedsClarification escalates to the triage owner.</summary>
    public const int ClarificationRounds = 3;

    /// <summary>Duplicate verdicts at or above this confidence open the DuplicateConfirmation gate.</summary>
    public const double DuplicateConfidence = 0.9;

    /// <summary>Request-changes re-plans per case; a fourth request escalates.</summary>
    public const int ChangeRequests = 3;

    /// <summary>Implement and verify attempts per approved plan (medium, high, xhigh).</summary>
    public const int ImplementAttempts = 3;

    /// <summary>The bound after the owner granted 2 more attempts (once per case).</summary>
    public const int ImplementAttemptsAfterGrant = 5;

    /// <summary>Consecutive budget stops before <c>implementation_budget_exhausted</c>.</summary>
    public const int ConsecutiveBudgetStops = 2;

    /// <summary>Soft-deadline re-runs per phase.</summary>
    public const int IncompleteReruns = 1;

    /// <summary>Investigation re-runs after NotLocalized or BudgetExhausted.</summary>
    public const int InvestigationRetries = 1;

    /// <summary>Scope-change requests per case.</summary>
    public const int ScopeChanges = 2;

    /// <summary>Publish head mismatches that re-implement; the next one escalates.</summary>
    public const int HeadMismatches = 1;

    /// <summary>CI repairs (Revising after a CI failure caused by the change).</summary>
    public const int CiRepairs = 2;

    /// <summary>PR revision rounds.</summary>
    public const int RevisionRounds = 3;

    /// <summary>The base-drift re-check period while a gate is open (Section 4.6).</summary>
    public static readonly TimeSpan DriftCheckEvery = TimeSpan.FromHours(24);

    /// <summary>Waiting in the lease queue longer than this escalates.</summary>
    public static readonly TimeSpan LeaseWaitLimit = TimeSpan.FromHours(24);

    /// <summary>The PR reconcile period while InReview.</summary>
    public static readonly TimeSpan PrReconcileEvery = TimeSpan.FromHours(6);

    /// <summary>InReview without activity for this long ends Abandoned.</summary>
    public static readonly TimeSpan PrStaleAfter = TimeSpan.FromDays(30);

    /// <summary>PR nudges at 2 and 7 business days.</summary>
    public static readonly IReadOnlyList<int> PrNudgeBusinessDays = [2, 7];

    /// <summary>No new <c>CiEvent</c> within this much business time after a re-run request notifies the case owner.</summary>
    public static readonly TimeSpan CiRerunWait = TimeSpan.FromHours(4);

    /// <summary>
    /// How long a fresh run waits in Received for its verified start <c>RegisterMessage</c> before it rejects the case
    /// (review finding SEC-1). Update-with-start delivers it in the first workflow task; this only absorbs a slow relay.
    /// </summary>
    public static readonly TimeSpan StartVerificationWait = TimeSpan.FromMinutes(10);

    /// <summary>Lease renewal period (Section 10.2).</summary>
    public static readonly TimeSpan LeaseRenewEvery = TimeSpan.FromMinutes(30);

    /// <summary>Parked cases escalate to the case owner after 1 business day (Section 10.5).</summary>
    public const int ParkedEscalateBusinessDays = 1;

    /// <summary>
    /// Automatic resume from Parked (LlmUnavailable, BudgetPaused) runs in jittered batches of 10% every 5 min, so a
    /// case waits a random slot of 0 to 10 batches (Section 4.4).
    /// </summary>
    public static readonly TimeSpan AutoResumeBatch = TimeSpan.FromMinutes(5);

    /// <summary>The number of jitter batches.</summary>
    public const int AutoResumeBatches = 10;

    /// <summary>Messages remembered for redelivery deduplication across continue-as-new.</summary>
    public const int SeenInboxIdsKept = 50;
}
