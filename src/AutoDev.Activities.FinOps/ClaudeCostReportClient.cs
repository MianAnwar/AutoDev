using System.Globalization;
using System.Net;
using System.Text.Json;
using AutoDev.Contracts;
using Microsoft.Extensions.Options;

namespace AutoDev.Activities.FinOps;

/// <summary>
/// The legacy Admin API cost report, <c>GET /v1/organizations/cost_report</c>, over raw HTTP (spec Section 10.10: it is
/// not in the SDKs; daily buckets up to the last UTC midnight; Priority Tier commitment rows omitted).
/// </summary>
// TODO(spec §10.10): the Usage and Cost Analytics API (beta analytics-usage-cost-2026-08-24) is open decision 22; this
// legacy report is the conservative fallback the spec names.
public sealed class ClaudeCostReportClient(HttpClient http, IOptions<FinOpsOptions> options) : IClaudeCostClient
{
    /// <summary>The retryable type for transient Admin API failures.</summary>
    public const string Transient = "CostReportUnavailable";

    /// <inheritdoc />
    public async Task<decimal> GetBilledUsdAsync(string adminKey, DateOnly day, CancellationToken cancellationToken = default)
    {
        string start = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T00:00:00Z";
        string end = day.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T00:00:00Z";
        decimal total = 0;
        string? page = null;
        do
        {
            string path = $"v1/organizations/cost_report?starting_at={start}&ending_at={end}&bucket_width=1d" + (page is null ? "" : $"&page={Uri.EscapeDataString(page)}");
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Add("x-api-key", adminKey);
            request.Headers.Add("anthropic-version", options.Value.AnthropicVersion);
            using HttpResponseMessage response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode) throw Map(response.StatusCode);
            using JsonDocument body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
            total += SumUsd(body.RootElement);
            page = body.RootElement.TryGetProperty("has_more", out JsonElement more) && more.GetBoolean() && body.RootElement.TryGetProperty("next_page", out JsonElement next)
                ? next.GetString() : null;
        }
        while (page is not null);
        return total;
    }

    /// <summary>
    /// Sums the USD results of a cost report page. <c>amount</c> is a decimal string in the lowest currency unit (cents).
    /// </summary>
    // VERIFY(spec §10.10): amounts are in cents of USD on the legacy cost report; confirm against a staging organization.
    public static decimal SumUsd(JsonElement page)
    {
        decimal cents = 0;
        foreach (JsonElement bucket in page.GetProperty("data").EnumerateArray())
        {
            foreach (JsonElement result in bucket.GetProperty("results").EnumerateArray())
            {
                if (result.TryGetProperty("currency", out JsonElement currency) && currency.GetString() != "USD") continue;
                cents += decimal.Parse(result.GetProperty("amount").GetString()!, NumberStyles.Number, CultureInfo.InvariantCulture);
            }
        }
        return cents / 100m;
    }

    private static Exception Map(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => new CostReportException(ErrorTypes.AdminAuth, false),
        HttpStatusCode.BadRequest or HttpStatusCode.NotFound => new CostReportException(ErrorTypes.CostReportBadRequest, false),
        _ => new CostReportException(Transient, true),
    };
}
