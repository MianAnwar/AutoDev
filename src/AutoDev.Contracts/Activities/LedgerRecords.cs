using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Model;

// Request records of ILedgerActivities (spec Section 8.8). Appends are idempotent by event key.
namespace AutoDev.Contracts.Activities;

/// <summary>
/// Input of <c>RecordCaseTransition</c>: one transaction that appends the ledger event, upserts the case read model and
/// enqueues the analytics outbox row.
/// </summary>
/// <param name="Trigger">The Section 4.4 trigger as a stable code, for example <c>outcome:Done</c> or <c>update:Cancel</c>.</param>
public sealed record CaseTransitionRecord(
    string Tenant,
    string CaseId,
    CaseStateName From,
    CaseStateName To,
    string Trigger,
    string EventKey,
    DateTimeOffset At,
    CaseStatus Status,
    string? TraceId = null);
