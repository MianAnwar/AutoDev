using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Audit;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Model;
using AutoDev.Workflows.Cases;
using Temporalio.Exceptions;
using Temporalio.Workflows;

namespace AutoDev.Workflows.Ops;

/// <summary>
/// Every 5 min (spec Sections 4.2 and 10.5): finds stalled cases (search attributes <c>State</c> and
/// <c>StateEnteredAt</c>), notification debt and cases parked for a business day, and nudges each. A nudge is an
/// unsigned hint; the case re-checks control state before it acts. The first run of each hour also anchors the ledger,
/// and the first run of each day verifies the chain (Section 8.8 names no workflow for them).
/// </summary>
[Workflow(VersioningBehavior = Temporalio.Common.VersioningBehavior.Pinned)]
public sealed class OpsSweeperWorkflow
{
    /// <summary>The longest healthy stay in a machine state: the longest soft deadline plus its 15 min margin, plus slack.</summary>
    public static readonly TimeSpan StallAfter = TimeSpan.FromHours(3);

    /// <summary>The sweep period of the schedule.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(5);

    /// <summary>Runs one sweep.</summary>
    [WorkflowRun]
    public async Task<int> RunAsync(OpsInput input)
    {
        DateTimeOffset now = Workflow.UtcNow;
        SweepRequest request = new(now, StallAfter, TimeSpan.FromDays(1));
        SweepResult found = await Workflow.ExecuteActivityAsync((IOpsActivities a) => a.FindCasesNeedingAttentionAsync(request), ActivityOptionsCatalog.OpsBatch);
        foreach (SweepItem item in found.Items)
        {
            Nudge nudge = new(item.Finding switch
            {
                SweepFinding.NotificationDebt => NudgeReason.NotificationDebt,
                SweepFinding.ParkedOverdue => NudgeReason.ParkedOverdue,
                _ => NudgeReason.Stalled,
            }, now);
            try
            {
                await Workflow.GetExternalWorkflowHandle<CaseWorkflow>(item.WorkflowId).SignalAsync(wf => wf.NudgeAsync(nudge));
            }
            catch (Exception e) when (e is TemporalException && !TemporalException.IsCanceledException(e))
            {
                // The case closed since the visibility query; nothing to nudge.
            }
        }
        if (now.Minute * 60 + now.Second < Every.TotalSeconds)
        {
            LedgerAnchorRequest anchor = new(input.Tenant, new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, 0, 0, TimeSpan.Zero));
            await Workflow.ExecuteActivityAsync((IOpsActivities a) => a.AnchorLedgerAsync(anchor), ActivityOptionsCatalog.ArtifactIo);
            if (now.Hour == 0)
            {
                LedgerVerifyRequest verify = new(input.Tenant);
                LedgerVerification verification = await Workflow.ExecuteActivityAsync((IOpsActivities a) => a.VerifyLedgerChainAsync(verify), ActivityOptionsCatalog.OpsBatch);
                if (!verification.Valid) throw new ApplicationFailureException("Ledger chain verification failed", errorType: "LedgerChainBroken", nonRetryable: true);
            }
        }
        return found.Items.Count;
    }
}
