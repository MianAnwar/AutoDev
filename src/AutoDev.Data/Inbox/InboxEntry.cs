namespace AutoDev.Data.Inbox;

/// <summary>An inbox row with its relay state.</summary>
public sealed record InboxEntry(InboxRow Row, InboxStatus Status, int Attempts, string? LastErrorCode, string? CaseId, DateTimeOffset? DispatchedAt);
