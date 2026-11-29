using System.Text.Json;
using AutoDev.Data.Inbox;
using AutoDev.Edge.Security.Verification;

namespace AutoDev.Ingress.GitHub;

/// <summary>
/// Reads the routing fields of the GitHub webhooks AutoDev uses (spec Sections 3.3 and 10.4) and ignores the rest. Webhooks
/// are hints: the case re-reads the PR with <c>FetchPrState</c> before any transition.
/// </summary>
public static class GitHubHints
{
    /// <summary>The events that can become hints.</summary>
    public static readonly IReadOnlySet<string> Events = new HashSet<string>(StringComparer.Ordinal)
    {
        "pull_request", "pull_request_review", "pull_request_review_comment", "issue_comment", "check_suite", "workflow_run",
    };

    /// <summary>
    /// The routing of an AutoDev hint, or null when the event is not about an AutoDev PR: PR, review and CI events need a head
    /// branch under <paramref name="branchPrefix"/>; an issue comment must be a <c>/autodev</c> command on a PR (its body is
    /// inspected for the prefix only, never stored outside <c>restricted</c>).
    /// </summary>
    public static InboxRouting? Parse(string eventName, ReadOnlySpan<byte> body, string branchPrefix)
    {
        if (!Events.Contains(eventName)) return null;
        try
        {
            using JsonDocument document = JsonDocument.Parse(body.ToArray());
            JsonElement root = document.RootElement;
            string? repo = Json.Text(root, "repository", "full_name");
            if (repo is null) return null;
            var common = new InboxRouting
            {
                Kind = InboxRoutingKinds.GitHubPr,
                GitHubEvent = eventName,
                GitHubAction = Json.Text(root, "action"),
                Repo = repo,
                SenderLogin = Json.Text(root, "sender", "login"),
            };
            return eventName switch
            {
                "pull_request" or "pull_request_review" or "pull_request_review_comment" => PullRequest(root, common, eventName, branchPrefix),
                "issue_comment" => Command(root, common),
                "check_suite" => Ci(root, common, "check_suite", Json.Text(root, "check_suite", "app", "name"), branchPrefix),
                _ => Ci(root, common, "workflow_run", Json.Text(root, "workflow_run", "name"), branchPrefix),
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static InboxRouting? PullRequest(JsonElement root, InboxRouting common, string eventName, string branchPrefix)
    {
        string? headRef = Json.Text(root, "pull_request", "head", "ref");
        if (headRef is null || !headRef.StartsWith(branchPrefix, StringComparison.Ordinal)) return null;
        long? commentId = eventName switch
        {
            "pull_request_review" => Json.Number(root, "review", "id"),
            "pull_request_review_comment" => Json.Number(root, "comment", "id"),
            _ => null,
        };
        return common with
        {
            PrNumber = (int?)Json.Number(root, "pull_request", "number"),
            HeadRef = headRef,
            HeadSha = Json.Text(root, "pull_request", "head", "sha"),
            Merged = Json.Flag(root, "pull_request", "merged"),
            CommentId = commentId,
        };
    }

    private static InboxRouting? Command(JsonElement root, InboxRouting common)
    {
        bool onPullRequest = root.TryGetProperty("issue", out JsonElement issue) && issue.TryGetProperty("pull_request", out JsonElement pr)
            && pr.ValueKind == JsonValueKind.Object;
        string? text = Json.Text(root, "comment", "body");
        if (!onPullRequest || text is null || !text.TrimStart().StartsWith("/autodev", StringComparison.OrdinalIgnoreCase)) return null;
        return common with { PrNumber = (int?)Json.Number(root, "issue", "number"), CommentId = Json.Number(root, "comment", "id") };
    }

    private static InboxRouting? Ci(JsonElement root, InboxRouting common, string objectName, string? workflowName, string branchPrefix)
    {
        JsonElement run = root.TryGetProperty(objectName, out JsonElement r) ? r : default;
        if (run.ValueKind != JsonValueKind.Object) return null;
        string? headRef = Json.Text(run, "head_branch");
        if (headRef is null || !headRef.StartsWith(branchPrefix, StringComparison.Ordinal)) return null;
        // Runs of cross-repo (fork) PRs list no pull_requests; the case resolves the PR from the branch and FetchPrState.
        int? prNumber = run.TryGetProperty("pull_requests", out JsonElement prs) && prs.ValueKind == JsonValueKind.Array && prs.GetArrayLength() > 0
            ? (int?)Json.Number(prs[0], "number")
            : null;
        return common with
        {
            Kind = InboxRoutingKinds.GitHubCi,
            HeadRef = headRef,
            HeadSha = Json.Text(run, "head_sha"),
            RunId = Json.Number(run, "id"),
            WorkflowName = workflowName,
            Conclusion = Json.Text(run, "conclusion"),
            PrNumber = prNumber,
        };
    }
}
