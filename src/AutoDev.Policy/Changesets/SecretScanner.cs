using System.Text.RegularExpressions;

namespace AutoDev.Policy.Changesets;

/// <summary>
/// Finds credential patterns in added lines (spec Section 9.1, secret leakage). It returns rule names and line numbers
/// only, never the matched text. A hit trips K2 for the repo through the workflow.
/// </summary>
// TODO(spec §9.1): run gitleaks with the organization ruleset on every changeset; these patterns are the in-process floor.
public static partial class SecretScanner
{
    /// <summary>The rule names that match <paramref name="line"/>.</summary>
    public static IEnumerable<string> Scan(string line)
    {
        if (PrivateKey().IsMatch(line)) yield return "private-key";
        if (AwsKey().IsMatch(line)) yield return "aws-access-key";
        if (GitHubToken().IsMatch(line)) yield return "github-token";
        if (SlackToken().IsMatch(line)) yield return "slack-token";
        if (AnthropicKey().IsMatch(line)) yield return "anthropic-key";
        if (AzureKey().IsMatch(line)) yield return "azure-storage-key";
        if (ConnectionStringPassword().IsMatch(line)) yield return "connection-string-password";
        if (JwtToken().IsMatch(line)) yield return "jwt";
    }

    [GeneratedRegex(@"-----BEGIN (?:RSA |EC |OPENSSH |DSA |PGP )?PRIVATE KEY", RegexOptions.CultureInvariant, 250)]
    private static partial Regex PrivateKey();

    [GeneratedRegex(@"\b(?:AKIA|ASIA)[0-9A-Z]{16}\b", RegexOptions.CultureInvariant, 250)]
    private static partial Regex AwsKey();

    [GeneratedRegex(@"\b(?:gh[pousr]_[A-Za-z0-9]{36,}|github_pat_[A-Za-z0-9_]{40,})\b", RegexOptions.CultureInvariant, 250)]
    private static partial Regex GitHubToken();

    [GeneratedRegex(@"\bxox[abposr]-[A-Za-z0-9-]{10,}", RegexOptions.CultureInvariant, 250)]
    private static partial Regex SlackToken();

    [GeneratedRegex(@"\bsk-ant-[A-Za-z0-9_-]{20,}", RegexOptions.CultureInvariant, 250)]
    private static partial Regex AnthropicKey();

    [GeneratedRegex(@"AccountKey=[A-Za-z0-9+/=]{40,}", RegexOptions.CultureInvariant, 250)]
    private static partial Regex AzureKey();

    [GeneratedRegex(@"(?i)\b(?:password|pwd)\s*=\s*[^;""'\s]{8,}", RegexOptions.CultureInvariant, 250)]
    private static partial Regex ConnectionStringPassword();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]{10,}\.eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}", RegexOptions.CultureInvariant, 250)]
    private static partial Regex JwtToken();
}
