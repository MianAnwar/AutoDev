namespace AutoDev.Data.Cases;

/// <summary>A thread-to-case mapping (spec Section 3.3: <c>case_threads</c>, <c>thread_key</c> unique among current mappings).</summary>
/// <param name="ReopenOf">The case this one reopens (<c>@AutoDev reopen</c>).</param>
public sealed record CaseThread(string CaseId, string ThreadKey, string Tenant, DateTimeOffset CreatedAt, string? ReopenOf);
