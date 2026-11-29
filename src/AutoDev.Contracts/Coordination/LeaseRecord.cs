namespace AutoDev.Contracts.Coordination;

/// <summary>A granted write lease (TTL 6 h, renewed every 30 min by the holder).</summary>
public sealed record LeaseRecord(string LeaseId, string CaseWorkflowId, IReadOnlyList<string> Paths, string LeaseToken, DateTimeOffset GrantedAt, DateTimeOffset ExpiresAt);
