using System.Text.Json;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Audit;
using AutoDev.Contracts.Model;

namespace AutoDev.Data.Ledger;

/// <summary>How a case transition is written to the ledger and the outbox.</summary>
public static class CaseTransitions
{
    /// <summary>The ledger action of a transition.</summary>
    public const string Action = "case.transition";

    /// <summary>The system actor that records transitions.</summary>
    public const string Actor = "autodev-orchestrator";

    /// <summary>The ledger event: object = the case workflow ID, payload hash over from, to and trigger.</summary>
    public static LedgerEventInput ToLedgerEvent(CaseTransitionRecord record) => new(
        record.Tenant, record.CaseId, record.EventKey, ActorKind.System, Actor, Action, WorkflowIds.Case(record.CaseId),
        LedgerHasher.Sha256Hex($"{record.From}|{record.To}|{record.Trigger}"), null, null, record.TraceId, record.At);

    /// <summary>The outbox payload (metadata only).</summary>
    public static string ToOutboxJson(CaseTransitionRecord record) => JsonSerializer.Serialize(
        new { record.CaseId, record.Tenant, From = record.From.ToString(), To = record.To.ToString(), record.Trigger, record.At }, ArtifactJson.Options);
}
