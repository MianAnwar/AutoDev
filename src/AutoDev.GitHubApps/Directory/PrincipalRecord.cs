namespace AutoDev.GitHubApps.Directory;

/// <summary>
/// One person's identities across systems, keyed by Entra object ID (spec Section 8.5): the UPN for commit trailers,
/// the GitHub login (EMU or SAML-mapped) for reviewer requests and the Slack user ID (SCIM) for DMs and private notices.
/// </summary>
public sealed record PrincipalRecord(string EntraOid, string Upn, string? GitHubLogin = null, string? SlackUserId = null, string? JiraAccountId = null);
