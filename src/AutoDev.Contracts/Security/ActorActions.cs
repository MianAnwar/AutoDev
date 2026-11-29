namespace AutoDev.Contracts.Security;

/// <summary>
/// The <c>act</c> claim of a <c>VerifiedActor</c> token. Each state-changing Update checks its action and subject
/// (spec Section 4.6). Subject conventions: gate actions use the gate workflow ID; case actions use the case workflow ID;
/// <see cref="CaseResume"/> uses the <c>PauseCommand.CommandId</c> being lifted, so one pair of assertions can resume a
/// batch paused by the same command.
/// </summary>
public static class ActorActions
{
    public const string GateDecide = "gate.decide";
    public const string GateWithdraw = "gate.withdraw";
    public const string GateReassign = "gate.reassign";
    public const string CaseCancel = "case.cancel";
    public const string CaseTakeOver = "case.takeover";
    public const string CaseRerun = "case.rerun";
    public const string CaseResume = "case.resume";

    /// <summary>Every action.</summary>
    public static IReadOnlyList<string> All { get; } =
        [GateDecide, GateWithdraw, GateReassign, CaseCancel, CaseTakeOver, CaseRerun, CaseResume];
}
