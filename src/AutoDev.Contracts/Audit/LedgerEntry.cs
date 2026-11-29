using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Audit;

/// <summary>
/// A sealed ledger row: <c>ledger_events(seq, tenant, case_id, ts, actor_type, actor_id, action, object_ref,
/// payload_sha256, policy_version, policy_decision_id, trace_id, prev_hash, hash)</c> plus the event key and class.
/// </summary>
public sealed record LedgerEntry(
    long Seq,
    string Tenant,
    string? CaseId,
    DateTimeOffset Ts,
    ActorKind ActorType,
    string ActorId,
    string Action,
    string? ObjectRef,
    string? PayloadSha256,
    string? PolicyVersion,
    string? PolicyDecisionId,
    string? TraceId,
    string EventKey,
    LedgerEventClass Class,
    string PrevHash,
    string Hash);
