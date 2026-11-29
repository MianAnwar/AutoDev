namespace AutoDev.Agents.Harness;

/// <summary>One <c>record_evidence</c> call (spec Section 5.3); <c>ValidateEvidence</c> checks the line range at the SHA.</summary>
/// <param name="QuoteSha256">The hash of the cited lines as <c>sandboxd</c> returned them when the evidence was recorded
/// (<see cref="EvidenceQuotes"/>). The harness computes it; the model never writes a hash.</param>
public sealed record EvidenceRecord(string Id, string Path, string Lines, string Claim, string? QuoteSha256 = null);
