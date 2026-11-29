namespace AutoDev.Activities.Integrations.Chat;

/// <summary>Portal links built by code (spec Section 6.5): the only URLs a card may carry, checked against the portal host.</summary>
public sealed class CardLinks(Uri portalBaseUrl)
{
    /// <summary>The allowlisted host.</summary>
    public string Host => portalBaseUrl.Host;

    /// <summary><c>&lt;portal&gt;/cases/{caseId}</c>, the audit trail.</summary>
    public CardLink Case(string caseId) => new("Audit trail", new Uri(portalBaseUrl, $"cases/{Uri.EscapeDataString(caseId)}"));

    /// <summary><c>&lt;portal&gt;/cases/{caseId}/plans/v{n}</c>.</summary>
    public CardLink Plan(string caseId, int planVersion) => new("View plan", new Uri(portalBaseUrl, $"cases/{Uri.EscapeDataString(caseId)}/plans/v{planVersion}"));

    /// <summary>The portal page of a gate (portal-only decisions and the 1 h fallback).</summary>
    public CardLink Gate(string caseId, string gateId) =>
        new("Decide in portal", new Uri(portalBaseUrl, $"cases/{Uri.EscapeDataString(caseId)}/gates/{Uri.EscapeDataString(gateId.Split('/')[^1])}"));

    /// <summary>Throws when <paramref name="link"/> is not an https URL on the portal host.</summary>
    public static Uri Check(CardLink link, string allowedHost) =>
        link.Url.Scheme == Uri.UriSchemeHttps && string.Equals(link.Url.Host, allowedHost, StringComparison.OrdinalIgnoreCase)
            ? link.Url
            : throw new InvalidOperationException("Card links must point at the portal host");
}
