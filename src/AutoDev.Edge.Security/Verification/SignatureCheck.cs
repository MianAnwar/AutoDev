namespace AutoDev.Edge.Security.Verification;

/// <summary>
/// Result of a shared-secret request signature check (spec Sections 3.2 and 8.5). Values are stable reason codes that
/// are safe to log; they never carry header or body content.
/// </summary>
public enum SignatureCheck
{
    Valid,
    /// <summary>A required header is absent.</summary>
    Missing,
    /// <summary>A header is present but not in the expected format.</summary>
    Malformed,
    /// <summary>The Slack timestamp is outside the 5-minute replay window.</summary>
    Stale,
    BadSignature,
}
