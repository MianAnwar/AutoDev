using AutoDev.Activities.GitHubWriter.Api;
using AutoDev.Activities.Tests.TestKit;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Model;
using Temporalio.Exceptions;

namespace AutoDev.Activities.Tests.GitHub;

/// <summary>Draft PRs, markers, labels and CI re-run requests on the fake GitHub (spec Sections 8.6, 10.4 and 10.5).</summary>
public sealed class PullRequestFlowTests
{
    private readonly FakeGitHub _github = new();
    private readonly WriterHarness _h;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public PullRequestFlowTests() => _h = new WriterHarness(_github);

    private async Task<OpenPrRequest> OpenRequestAsync(string narrative)
    {
        ArtifactScope scope = TestStores.Scope("50-publish");
        ArtifactRef narrativeRef = await _h.Stores.Writer.PutTextAsync(scope, "pr.narrative", "test", narrative, cancellationToken: Ct);
        ArtifactRef provenance = await _h.Stores.Writer.PutTextAsync(scope, "pr.provenance", "test", "### Provenance\nCase AD-2026-004211, plan v1 sha256:3f9a1c27, Jira TK-2291", cancellationToken: Ct);
        return new OpenPrRequest(scope, WriterHarness.Target, "main", "ssi-autodev", IdempotencyKeys.Branch(TestStores.CaseId, 1), narrativeRef, provenance,
            PrLabels.ForNewPr(RiskTier.Medium, AutonomyLevel.L2, CaseKind.Bug));
    }

    [Fact]
    public async Task DraftPrIsLookedUpByHeadBeforeCreate()
    {
        OpenPrRequest request = await OpenRequestAsync("Fix overnight shift window");
        PrRef first = await _h.Activities.OpenDraftPullRequestAsync(request);
        PrRef second = await _h.Activities.OpenDraftPullRequestAsync(request);
        Assert.Equal(first, second);
        PullRequestInfo pr = await _github.GetPullRequestAsync(WriterHarness.Target, first.Number, Ct);
        Assert.True(pr.Draft);
        Assert.Equal(["ai-generated", "autonomy:L2", "risk:medium"], _github.LabelsOf(WriterHarness.Target, first.Number));
    }

    [Fact]
    public async Task PrsFromOutsideTheBotOrgAreRefused()
    {
        OpenPrRequest request = await OpenRequestAsync("x") with { HeadOwner = "someone-else" };
        var failure = await Assert.ThrowsAsync<ApplicationFailureException>(() => _h.Activities.OpenDraftPullRequestAsync(request));
        Assert.Equal(ErrorTypes.GitHubUnprocessable, failure.ErrorType);
    }

    [Fact]
    public async Task PrCommentMarkerIsSearchedFirst()
    {
        PrRef pr = await _h.Activities.OpenDraftPullRequestAsync(await OpenRequestAsync("Fix"));
        var request = new PrCommentRequest(pr, TestStores.CaseId, "stopped", PrCommentKind.Stopped, []);
        PrCommentRef first = await _h.Activities.PostPrCommentAsync(request);
        PrCommentRef second = await _h.Activities.PostPrCommentAsync(request);
        Assert.Equal((first.CommentId, false, true), (second.CommentId, first.AlreadyExisted, second.AlreadyExisted));
        IssueCommentInfo comment = Assert.Single(_github.CommentsOf(WriterHarness.Target, pr.Number));
        Assert.EndsWith("<!-- autodev:AD-2026-004211:stopped -->", comment.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CiRerunAsksOnlyTheCaseOwnerOnce()
    {
        PrRef pr = await _h.Activities.OpenDraftPullRequestAsync(await OpenRequestAsync("Fix"));
        var request = new CiRerunRequest(pr, TestStores.CaseId, 9001, "oid-palvarez");
        await _h.Activities.RequestCiRerunAsync(request);
        PrCommentRef again = await _h.Activities.RequestCiRerunAsync(request);
        Assert.True(again.AlreadyExisted);
        string body = Assert.Single(_github.CommentsOf(WriterHarness.Target, pr.Number)).Body;
        Assert.StartsWith("@palvarez ", body, StringComparison.Ordinal);
        Assert.Single(body.Split('@').Skip(1));
        Assert.Contains("<!-- autodev:AD-2026-004211:ci-rerun:9001 -->", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ModelTextInThePrBodyIsNeutralized()
    {
        OpenPrRequest request = await OpenRequestAsync(
            "Fix overnight shifts. Fixes #12 and closes ssi/other#7. Thanks @mchen and @ssi/timekeeping. " +
            "See https://evil.example/x ![img](https://evil.example/i.png) [docs](https://evil.example) <!-- autodev:AD-2026-004211:stopped -->");
        // The fake records no body, so render it the way the activity does.
        string narrative = System.Text.Encoding.UTF8.GetString(await _h.Stores.Artifacts.GetContentAsync(request.NarrativeRef, Ct));
        string provenance = System.Text.Encoding.UTF8.GetString(await _h.Stores.Artifacts.GetContentAsync(request.ProvenanceRef, Ct));
        string body = AutoDev.Activities.GitHubWriter.Text.PrTemplates.Body(narrative, provenance);

        Assert.Contains("`@mchen`", body, StringComparison.Ordinal);
        Assert.Contains("`@ssi/timekeeping`", body, StringComparison.Ordinal);
        Assert.Contains("refs `#12`", body, StringComparison.Ordinal);
        Assert.Contains("refs `ssi/other#7`", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Fixes #12", body, StringComparison.Ordinal);
        Assert.DoesNotContain("https://", body, StringComparison.Ordinal);
        Assert.DoesNotContain("<!--", body, StringComparison.Ordinal);
        Assert.DoesNotContain("](", body, StringComparison.Ordinal);
        Assert.Contains("Jira TK-2291", body, StringComparison.Ordinal);   // the provenance block is code-built and kept as is
        Assert.Contains("AutoDev (AI)", body, StringComparison.Ordinal);
    }
}
