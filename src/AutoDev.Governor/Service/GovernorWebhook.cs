using System.Text.Json;
using AutoDev.Contracts;
using AutoDev.Edge.Security.Verification;

namespace AutoDev.Governor.Service;

/// <summary>
/// The Governor app's webhook receiver (spec Section 8.4): verifies <c>X-Hub-Signature-256</c>, finds the PRs an event affects
/// and queues them; evaluation is idempotent, so redeliveries only re-post the same check. Answers 202 at once.
/// </summary>
public static class GovernorWebhook
{
    /// <summary>The largest webhook body read.</summary>
    public const int MaxBodyBytes = 5 * 1024 * 1024;

    /// <summary>Handles one delivery.</summary>
    public static async Task<IResult> HandleAsync(HttpContext http, GovernorQueue queue, GovernorOptions options, TimeProvider time, CancellationToken ct)
    {
        if (http.Request.ContentLength > MaxBodyBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        using var buffer = new MemoryStream();
        await http.Request.Body.CopyToAsync(buffer, ct);
        if (buffer.Length > MaxBodyBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        byte[] body = buffer.ToArray();
        SignatureCheck check = GitHubWebhookSignature.Verify(options.WebhookSecretBytes(),
            http.Request.Headers[GitHubWebhookSignature.SignatureHeader].FirstOrDefault(), body);
        if (check != SignatureCheck.Valid) return Results.Unauthorized();

        string? eventName = http.Request.Headers[GitHubWebhookSignature.EventHeader].FirstOrDefault();
        foreach ((RepoId repo, int number) in AffectedPullRequests(eventName, body))
            queue.Enqueue(new GovernorJob(repo, number, time.GetUtcNow()));
        return Results.Accepted();
    }

    /// <summary>The PRs whose governance an event can change; empty for anything else (including the Governor's own check).</summary>
    public static IReadOnlyList<(RepoId Repo, int Number)> AffectedPullRequests(string? eventName, byte[] body)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            JsonElement root = document.RootElement;
            if (!root.TryGetProperty("repository", out JsonElement repository) || repository.GetProperty("full_name").GetString() is not { } fullName)
                return [];
            RepoId repo = RepoId.Parse(fullName);
            string? action = root.TryGetProperty("action", out JsonElement a) ? a.GetString() : null;
            IEnumerable<int> numbers = (eventName, action) switch
            {
                ("pull_request", "opened" or "synchronize" or "reopened" or "edited" or "ready_for_review") => [Number(root, "pull_request")],
                ("pull_request_review", "submitted" or "dismissed" or "edited") => [Number(root, "pull_request")],
                ("check_run", "completed" or "rerequested") when IsOtherCheckOrRerequest(root, action) => Linked(root, "check_run"),
                ("check_suite", "completed" or "rerequested") => Linked(root, "check_suite"),
                _ => [],
            };
            return numbers.Where(n => n > 0).Distinct().Select(n => (repo, n)).ToList();
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return [];
        }
    }

    // A completed run of the Governor's own check must not trigger another evaluation (that would loop).
    private static bool IsOtherCheckOrRerequest(JsonElement root, string? action) =>
        action == "rerequested" || root.GetProperty("check_run").GetProperty("name").GetString() != GovernorOptions.CheckName;

    private static int Number(JsonElement root, string property) => root.GetProperty(property).GetProperty("number").GetInt32();

    private static IEnumerable<int> Linked(JsonElement root, string property) =>
        root.GetProperty(property).TryGetProperty("pull_requests", out JsonElement prs) && prs.ValueKind == JsonValueKind.Array
            ? prs.EnumerateArray().Select(p => p.GetProperty("number").GetInt32()).ToList()
            : [];
}
