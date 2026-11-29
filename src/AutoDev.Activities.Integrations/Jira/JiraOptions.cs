using AutoDev.Contracts.Activities;

namespace AutoDev.Activities.Integrations.Jira;

/// <summary>How the Jira client authenticates (spec Section 3.1: workload identity to Key Vault).</summary>
public enum JiraAuthMode
{
    /// <summary>A service account email plus an API token read from Key Vault (or user-secrets in Local).</summary>
    ApiToken,
    /// <summary>An Entra access token for the configured scope.</summary>
    Entra,
}

/// <summary>Options bound from <c>AutoDev:Jira</c>.</summary>
public sealed class JiraOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:Jira";

    /// <summary><c>Fake</c> or <c>Live</c>. Defaults by mode: Local is Fake, Production is Live.</summary>
    public string? Client { get; set; }

    /// <summary>The Jira Cloud site, for example <c>https://ccstaffing.atlassian.net/</c>.</summary>
    public Uri? BaseUrl { get; set; }

    /// <summary>The authentication mode.</summary>
    public JiraAuthMode Auth { get; set; } = JiraAuthMode.ApiToken;

    /// <summary>The service account email for API-token auth.</summary>
    public string? Email { get; set; }

    /// <summary>The Key Vault secret URI holding the API token (Production).</summary>
    public Uri? ApiTokenSecret { get; set; }

    /// <summary>Local only: the API token from user-secrets.</summary>
    public string? ApiToken { get; set; }

    /// <summary>The Entra scope for <see cref="JiraAuthMode.Entra"/>.</summary>
    public string? EntraScope { get; set; }

    /// <summary>The status name each target maps to (workflows differ per project).</summary>
    public Dictionary<JiraTarget, string> StatusNames { get; set; } = new()
    {
        [JiraTarget.Triaged] = "Triaged",
        [JiraTarget.InReview] = "In Review",
        [JiraTarget.Done] = "Done",
        [JiraTarget.WontDo] = "Won't Do",
        [JiraTarget.Closed] = "Closed",
    };

    /// <summary>The Jira security level ID for security-sensitive issues (Section 6.5: AppSec intake).</summary>
    public string? SecurityLevelId { get; set; }

    /// <summary>The project for privacy tickets.</summary>
    public string PrivacyProjectKey { get; set; } = "PRIV";

    /// <summary>The project for SEC rotation tickets.</summary>
    public string SecurityProjectKey { get; set; } = "SEC";
}
