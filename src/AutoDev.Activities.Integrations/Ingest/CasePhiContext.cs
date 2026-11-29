using AutoDev.Activities.Integrations.Control;
using AutoDev.Contracts.Activities;
using AutoDev.Data.Ledger;

namespace AutoDev.Activities.Integrations.Ingest;

/// <summary>
/// Whether any human text of a case held PHI (spec Section 6.4, review finding HYG-6). <c>RedactAndScan</c> ledgers a
/// <c>guardrail.phi_in</c> event for each such text; from then on outbound DLP treats the case's outbound text as a
/// patient context, so unit names, rooms and dates of care in it block.
/// </summary>
public static class CasePhiContext
{
    private static readonly string PhiInAction = $"guardrail.{GuardrailService.TypeName(GuardrailEventType.PhiIn)}";

    /// <summary>True when the case's ledger records PHI in an ingested human text.</summary>
    public static async Task<bool> CaseHadPhiAsync(this ILedgerStore ledger, string tenant, string caseId, CancellationToken cancellationToken) =>
        (await ledger.ReadCaseAsync(tenant, caseId, cancellationToken)).Any(e => e.Action == PhiInAction);
}
