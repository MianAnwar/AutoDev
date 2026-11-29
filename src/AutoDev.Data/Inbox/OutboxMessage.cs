namespace AutoDev.Data.Inbox;

/// <summary>An analytics outbox row (spec Section 3.1 "outbox for analytics").</summary>
public sealed record OutboxMessage(long Id, string Topic, string Key, string PayloadJson, DateTimeOffset CreatedAt);
