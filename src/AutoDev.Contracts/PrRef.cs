namespace AutoDev.Contracts;

/// <summary>A cross-repo draft PR in the target repo, opened from the bot-org fork (spec Section 8.6).</summary>
/// <param name="Repo">The target repo.</param>
/// <param name="HeadOwner">The bot-org fork owner, for example <c>ssi-autodev</c>.</param>
/// <param name="HeadBranch"><c>autodev/{caseId}/v{planVersion}</c>.</param>
public sealed record PrRef(RepoId Repo, int Number, string? HeadOwner = null, string? HeadBranch = null);
