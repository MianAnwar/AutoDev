using AutoDev.Contracts;
using AutoDev.Data.Inbox;
using AutoDev.Edge.Security.Inbox;
using AutoDev.Edge.Security.Verification;

namespace AutoDev.Ingress.GitHub;

/// <summary>
/// <c>/github/webhooks</c> (spec Sections 3.1, 8.5, 9.1 and 10.4): <c>X-Hub-Signature-256</c> over the raw body, then an inbox
/// row keyed <c>gh:{X-GitHub-Delivery}</c> (kept at least 45 days, because the HMAC has no timestamp and redeliveries reuse
/// the ID). Acknowledged with 202 well inside GitHub's 10 s.
/// </summary>
public static class GitHubEndpoint
{
    private const string Source = "github";

    /// <summary>Handles one delivery.</summary>
    public static async Task<IResult> HandleAsync(HttpContext http, IngressPipeline pipeline, CancellationToken ct)
    {
        byte[]? body = await Http.RawBody.ReadAsync(http.Request, pipeline.Options.GitHubMaxBytes, ct);
        if (body is null) return pipeline.Reject(Source, "too_large", StatusCodes.Status413PayloadTooLarge);
        SignatureCheck check = GitHubWebhookSignature.Verify(pipeline.Options.GitHubSecretBytes(),
            http.Request.Headers[GitHubWebhookSignature.SignatureHeader].FirstOrDefault(), body);
        if (check != SignatureCheck.Valid) return pipeline.Reject(Source, check.ToString(), StatusCodes.Status401Unauthorized);

        string? delivery = http.Request.Headers[GitHubWebhookSignature.DeliveryHeader].FirstOrDefault();
        string? eventName = http.Request.Headers[GitHubWebhookSignature.EventHeader].FirstOrDefault();
        if (string.IsNullOrEmpty(delivery) || string.IsNullOrEmpty(eventName)) return pipeline.Reject(Source, "missing_headers", StatusCodes.Status400BadRequest);
        if (eventName == "ping") return Results.Ok();

        string key = IdempotencyKeys.GitHubDelivery(delivery);
        if (await pipeline.IsDuplicateAsync(Source, key, ct)) return Results.Accepted();
        InboxRouting? routing = GitHubHints.Parse(eventName, body, pipeline.Options.GitHubBranchPrefix);
        if (routing is null) return pipeline.Drop(Source, "not_an_autodev_hint", Results.Accepted());
        return await pipeline.PersistAsync(new InboxSubmission(pipeline.Tenant, key, Source, body, "application/json", routing), Results.Accepted(), ct);
    }
}
