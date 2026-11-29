namespace AutoDev.Workflows.Cases;

/// <summary>The side effects a transition asks <c>CaseWorkflow</c> to perform (the Action column of spec Section 4.4).</summary>
public enum CaseActionKind
{
    /// <summary>A templated thread post (<c>PostThreadMessage</c>).</summary>
    ThreadMessage,
    /// <summary>Edit the case card in place (<c>UpdateCaseCard</c>).</summary>
    UpdateCard,
    /// <summary>Post a card of another type (shadow acknowledgement, shadow card, routed-to-security).</summary>
    PostCard,
    CreateJira,
    TransitionJira,
    AssignJira,
    CommentJira,
    /// <summary><c>PostPrComment</c> (Stopped) plus the <c>autodev:stopped</c> label.</summary>
    StopPr,
    PrivateNotice,
    PrivacyTicket,
    Guardrail,
    OpsNotice,
    AdjustBudget,
    /// <summary>Start <c>LearningWorkflow</c> with <c>ParentClosePolicy.Abandon</c>.</summary>
    StartLearning,
    /// <summary>Signal <c>DropClaim</c> to the repo coordinator: the PR closed.</summary>
    DropSoftClaim,
    /// <summary><c>MarkSuperseded</c> on downstream artifacts plus a ledger event (re-runs, Section 4.7).</summary>
    Supersede,
    /// <summary><c>RequestCiRerun</c>: a PR comment asking the case owner to re-run the failed run once.</summary>
    RequestCiRerun,
}
