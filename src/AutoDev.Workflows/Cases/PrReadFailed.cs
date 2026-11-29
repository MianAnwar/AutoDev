namespace AutoDev.Workflows.Cases;

/// <summary><c>FetchPrState</c> failed after its retries; the case stays InReview and the next reconcile retries (Section 10.6).</summary>
public sealed record PrReadFailed
{
    /// <summary>The single instance.</summary>
    public static PrReadFailed Instance { get; } = new();
}
