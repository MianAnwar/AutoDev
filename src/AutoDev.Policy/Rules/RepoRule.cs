namespace AutoDev.Policy.Rules;

/// <summary>One repo of the service catalog (spec Sections 2.3 row 9 and 8.3). The base branch comes only from here.</summary>
public sealed class RepoRule
{
    /// <summary><c>owner/name</c>.</summary>
    public string Repo { get; set; } = "";

    public bool Allowlisted { get; set; }

    public string Tenant { get; set; } = "";

    public string BaseBranch { get; set; } = "main";

    public string Team { get; set; } = "";

    /// <summary>Catalog components; the first is the default.</summary>
    public List<string> Components { get; set; } = [];

    public List<string> Lobs { get; set; } = [];

    public string? JiraProject { get; set; }

    public string? CaseOwnerOid { get; set; }

    public string? TriageOwnerOid { get; set; }

    /// <summary>Where out-of-scope requests for this repo go.</summary>
    public string? OwningTeamPointer { get; set; }

    /// <summary>The bot organization of this repo's fork, when it differs from <see cref="RoutingPolicy.ForkOwner"/>.</summary>
    public string? ForkOwner { get; set; }

    /// <summary>New repos run in L0 for the first two weeks.</summary>
    public DateOnly? OnboardedAt { get; set; }
}
