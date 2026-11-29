using Temporalio.Common;

namespace AutoDev.Contracts;

/// <summary>
/// Temporal search attributes (spec Sections 4.2, 7.1, 7.5 and 10.5). Values are metadata only: never PHI, message
/// text or personal data.
/// </summary>
public static class AutoDevSearchAttributes
{
    /// <summary>The case ID (Section 7.1).</summary>
    public static readonly SearchAttributeKey<string> CaseId = SearchAttributeKey.CreateKeyword("CaseId");

    /// <summary>The <c>CaseStateName</c> as text; <c>OpsSweeperWorkflow</c> finds stalls with it.</summary>
    public static readonly SearchAttributeKey<string> State = SearchAttributeKey.CreateKeyword("State");

    /// <summary>When the current state was entered.</summary>
    public static readonly SearchAttributeKey<DateTimeOffset> StateEnteredAt = SearchAttributeKey.CreateDateTimeOffset("StateEnteredAt");

    /// <summary>Set when a best-effort notification exhausts its retries; the sweeper reconciles it (Section 10.5).</summary>
    public static readonly SearchAttributeKey<bool> NotificationDebt = SearchAttributeKey.CreateBool("NotificationDebt");

    /// <summary>The <c>ParkReason</c> while Parked, for the portal parking lot (AutoDev addition; Section 10.5 names the reason, not the attribute).</summary>
    public static readonly SearchAttributeKey<string> ParkReason = SearchAttributeKey.CreateKeyword("ParkReason");

    /// <summary>The tenant (AutoDev addition; per-tenant namespaces make it informational).</summary>
    public static readonly SearchAttributeKey<string> Tenant = SearchAttributeKey.CreateKeyword("Tenant");

    /// <summary>Every key, for namespace registration.</summary>
    public static IReadOnlyList<SearchAttributeKey> All { get; } = [CaseId, State, StateEnteredAt, NotificationDebt, ParkReason, Tenant];
}
