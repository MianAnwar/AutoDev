using System.Text.Json.Serialization;

// Request and response records of IFinOpsActivities (spec Section 10.10). Only autodev-finops holds the Admin API key.
namespace AutoDev.Contracts.Activities;

/// <summary>Input of <c>FetchClaudeCostReport</c> for one tenant organization and UTC day.</summary>
public sealed record CostReportRequest(string Tenant, DateOnly Day);

/// <summary>Where the billed figure came from.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CostReportSource>))]
public enum CostReportSource
{
    /// <summary>The Usage and Cost Analytics API (Admin-plane beta; open decision 22).</summary>
    AnalyticsApi,
    /// <summary>The legacy <c>GET /v1/organizations/cost_report</c> fallback.</summary>
    LegacyCostReport,
}

/// <summary>Result of <c>FetchClaudeCostReport</c>.</summary>
public sealed record CostReport(string Tenant, DateOnly Day, decimal BilledUsd, CostReportSource Source, ArtifactRef? ReportRef = null);

/// <summary>Input of <c>ReconcileCostLedger</c>.</summary>
public sealed record CostReconciliationRequest(string Tenant, DateOnly Day, CostReport Report);

/// <summary>Result of <c>ReconcileCostLedger</c>; drift over 5% alerts.</summary>
public sealed record CostReconciliation(decimal LedgerUsd, decimal BilledUsd, decimal DriftPercent, bool AlertRaised, int CorrectedEntries);

/// <summary>Input of <c>RotateClaudeApiKey</c> (every 30 days, with an overlap period).</summary>
public sealed record KeyRotationRequest(string Tenant, string Workspace);

/// <summary>Result of <c>RotateClaudeApiKey</c>. The key value never leaves Key Vault.</summary>
public sealed record KeyRotationResult(string NewKeyId, DateTimeOffset OverlapUntil, bool Rotated);
