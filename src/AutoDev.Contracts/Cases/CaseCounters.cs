namespace AutoDev.Contracts.Cases;

/// <summary>Loop counters for the bounds of spec Section 4.5. Carried in <see cref="CaseSnapshot"/>.</summary>
public sealed record CaseCounters
{
    /// <summary>Clarification rounds (bound 3).</summary>
    public int ClarificationRounds { get; init; }

    /// <summary>Request-changes re-plans per case (bound 3; a fourth escalates).</summary>
    public int ChangeRequests { get; init; }

    /// <summary>Implement and verify attempts for the approved plan (bound 3, or 5 after one grant).</summary>
    public int ImplementAttempts { get; init; }

    /// <summary>Consecutive budget stops (bound 2).</summary>
    public int ConsecutiveBudgetStops { get; init; }

    /// <summary>Scope-change requests per case (bound 2).</summary>
    public int ScopeChanges { get; init; }

    /// <summary>Publish head mismatches (bound 1 re-implementation).</summary>
    public int HeadMismatches { get; init; }

    /// <summary>CI repairs (bound 2).</summary>
    public int CiRepairs { get; init; }

    /// <summary>PR revision rounds (bound 3).</summary>
    public int RevisionRounds { get; init; }

    /// <summary>Whether the owner already granted 2 extra attempts (once per case).</summary>
    public bool ExtraAttemptsGranted { get; init; }

    /// <summary>Soft-deadline re-runs per phase slug (bound 1).</summary>
    public IReadOnlyDictionary<string, int> IncompleteReruns { get; init; } = new Dictionary<string, int>();

    /// <summary>Gates opened so far; the next gate is <c>case/{caseId}/gate/{GatesOpened + 1}</c>.</summary>
    public int GatesOpened { get; init; }
}
