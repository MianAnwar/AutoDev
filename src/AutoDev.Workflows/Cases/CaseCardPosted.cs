using AutoDev.Contracts.Activities;

namespace AutoDev.Workflows.Cases;

/// <summary>Result of posting the case card at Received; a failure is notification debt, never a park.</summary>
public sealed record CaseCardPosted(ChatMessageRef? Card)
{
    /// <summary>The card could not be posted.</summary>
    public static CaseCardPosted Debt { get; } = new((ChatMessageRef?)null);
}
