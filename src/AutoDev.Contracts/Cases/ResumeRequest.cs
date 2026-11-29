namespace AutoDev.Contracts.Cases;

/// <summary>
/// The <c>Resume</c> Update argument (spec Sections 4.4 and 8.7): <c>VerifiedActor</c> assertions for
/// <c>case.resume</c>, bound to the pause command being lifted. K2 and above need two distinct ones (APO and SEC);
/// see <c>ResumeRules</c>.
/// </summary>
/// <param name="ReasonRef">An optional written reason, as an inbox ref that passes <c>IngestHumanText</c>.</param>
public sealed record ResumeRequest(IReadOnlyList<string> AssertionTokens, string PauseCommandId, InboxRef? ReasonRef = null);
