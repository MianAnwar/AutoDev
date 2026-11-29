namespace AutoDev.Activities.Integrations.WorkContext;

/// <summary>Options bound from <c>AutoDev:WorkContext</c> (spec Sections 2.3 rows 8 and 22a).</summary>
public sealed class WorkContextOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:WorkContext";

    /// <summary>The Jira project per repo (<c>owner/name</c>), from the service catalog.</summary>
    public Dictionary<string, string> JiraProjects { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The Jira project searched when the repo is not known yet.</summary>
    public string? DefaultJiraProject { get; set; }

    /// <summary>The bot organization, whose PRs belong to AutoDev cases.</summary>
    public string BotOrg { get; set; } = "";
}
