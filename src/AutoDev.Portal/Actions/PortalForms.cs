using System.Text.RegularExpressions;
using AutoDev.Contracts.Model;

namespace AutoDev.Portal.Actions;

/// <summary>A gate decision posted from the confirm step of a gate page (the page showed the plan digest first).</summary>
public sealed class DecisionForm
{
    public string CaseId { get; set; } = "";
    public int GateNumber { get; set; }
    public string Nonce { get; set; } = "";
    public int PlanVersion { get; set; }
    public string PlanSha256 { get; set; } = "";
    public DecisionKind Decision { get; set; }

    /// <summary>The plan option (one of <see cref="PlanOptions.All"/>); required for an Approve on a PlanApproval gate.</summary>
    public string? Option { get; set; }

    /// <summary>
    /// The written reason (required when the gate requires step-up); stored only in <c>restricted</c> and referenced by an
    /// inbox ref.
    /// </summary>
    public string? Reason { get; set; }

    /// <summary>The approver ticked the overlap acknowledgement (shown when <c>GateView.OverlapAcknowledgementRequired</c>).</summary>
    public bool OverlapAcknowledged { get; set; }

    /// <summary>The approver ticked the quarantine acknowledgement (shown when <c>GateView.QuarantineAcknowledgementRequired</c>).</summary>
    public bool QuarantineAcknowledged { get; set; }

    /// <summary>The new case cap in USD for an Approve on a BudgetExtension gate (spec Section 10.10).</summary>
    public decimal? NewCapUsd { get; set; }
}

/// <summary>The plan options a PlanApproval gate offers (spec Section 5.2: the planner proposes options A, B and C).</summary>
public static class PlanOptions
{
    /// <summary>Every option, in the order the gate page lists them.</summary>
    public static readonly IReadOnlyList<string> All = ["A", "B", "C"];
}

/// <summary>A parking-lot re-run (spec Section 4.7, Retry mode).</summary>
public sealed class RerunForm
{
    public string CaseId { get; set; } = "";
    public PhaseKind Phase { get; set; }
    public int FromAttempt { get; set; } = 1;
    public string ReasonCode { get; set; } = "";
}

/// <summary>A kill-switch engagement (spec Section 8.7).</summary>
public sealed class EngageForm
{
    public PauseLevel Level { get; set; } = PauseLevel.K1;
    public KillSwitchScopeKind ScopeKind { get; set; } = KillSwitchScopeKind.Global;
    public string? ScopeValue { get; set; }
    public string ReasonCode { get; set; } = "";
}

/// <summary>One resume assertion for an engaged switch.</summary>
public sealed class ResumeForm
{
    public string SwitchId { get; set; } = "";
}

/// <summary>Fixed reason codes: never free text in workflow payloads or the ledger.</summary>
public static partial class ReasonCodes
{
    /// <summary>Re-run reasons offered in the parking lot (AutoDev convention).</summary>
    public static readonly IReadOnlyList<string> Rerun = ["infra_recovered", "dependency_restored", "budget_extended", "config_corrected"];

    /// <summary>Kill-switch reasons offered on the kill-switch page (AutoDev convention).</summary>
    public static readonly IReadOnlyList<string> KillSwitch = ["incident", "phi_egressed", "secret_exposed", "anomaly", "drill"];

    /// <summary>True for a lowercase snake_case code of 3 to 40 characters.</summary>
    public static bool IsCode(string? value) => value is not null && CodePattern().IsMatch(value);

    [GeneratedRegex("^[a-z][a-z0-9_]{2,39}$", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();
}
