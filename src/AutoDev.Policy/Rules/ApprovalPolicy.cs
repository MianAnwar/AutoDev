using AutoDev.Contracts.Model;

namespace AutoDev.Policy.Rules;

/// <summary><c>approvals.yaml</c>: the approval matrix and gate rules (spec Sections 4.6 and 8.4).</summary>
public sealed class ApprovalPolicy
{
    /// <summary>Approver group prefix: <c>grp-autodev-approvers-</c> plus the team.</summary>
    public string ApproverGroupPrefix { get; set; } = "grp-autodev-approvers-";

    /// <summary>
    /// The Entra Conditional Access authentication context a step-up gate requires in the token's <c>acrs</c>
    /// (Section 8.4, review finding SEC-7). The portal's default is <c>c1</c>.
    /// </summary>
    public string StepUpAuthContext { get; set; } = "c1";

    /// <summary>Keys: Low, Medium, MediumFeature, High, HighFeature.</summary>
    public Dictionary<string, TierApproval> Tiers { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Non-plan gates: Clarification, DuplicateConfirmation, Escalation, BudgetExtension.</summary>
    public Dictionary<GateKind, GateRule> Gates { get; set; } = [];

    public CalendarRule Calendar { get; set; } = new();

    public Dictionary<string, CalendarRule> TeamCalendars { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
