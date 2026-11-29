using System.Net;
using AutoDev.Activities.GitHubWriter;
using AutoDev.Activities.Tests.TestKit;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Model;
using AutoDev.Data.KillSwitches;
using Octokit;
using Temporalio.Exceptions;
using CommitRequest = AutoDev.Contracts.Activities.CommitRequest;

namespace AutoDev.Activities.Tests.GitHub;

/// <summary>
/// The Writer's commit path over Octokit with recorded fixtures (spec Sections 8.6, 10.4, 10.6): proxy-only egress, Git
/// Data API, idempotent retries, HeadMismatch instead of force, and no ref deletes.
/// </summary>
public sealed class GitHubWriterTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task NewBranchIsCommittedThroughTheProxyWithGitDataApi()
    {
        var h = new WriterHarness();
        bool created = false;
        h.WithGitData()
            .On(HttpMethod.Get, "AD-2026-004211", _ => created
                ? StubHttpHandler.Response(HttpStatusCode.OK, Golden.Fixture("github/ref-new-commit.json"))
                : StubHttpHandler.Response(HttpStatusCode.NotFound, Golden.Fixture("github/not-found.json")))
            .On(HttpMethod.Post, "git/refs", _ => { created = true; return StubHttpHandler.Response(HttpStatusCode.Created, Golden.Fixture("github/ref-new-commit.json")); });

        CommitResult result = await h.Activities.CreateBranchAndCommitAsync(await h.CommitRequestAsync());

        Assert.Equal((WriterHarness.NewCommit, false), (result.CommitSha, result.AlreadyExisted));
        Assert.All(h.Handler.Requests, r => Assert.Equal(WriterHarness.Proxy.Host, r.Uri.Host));
        Assert.All(h.Handler.Requests.Where(r => r.Uri.AbsolutePath.Contains("/repos/", StringComparison.Ordinal)),
            r => Assert.Contains("/repos/ssi-autodev/", r.Uri.AbsolutePath, StringComparison.Ordinal));
        Assert.DoesNotContain(h.Handler.Requests, r => r.Method == HttpMethod.Delete);

        RecordedRequest tree = h.Handler.Requests.Single(r => r.Uri.AbsolutePath.EndsWith("/git/trees", StringComparison.Ordinal));
        Assert.Contains("\"base_tree\":\"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\"", tree.Body, StringComparison.Ordinal);
        Assert.Contains("{\"path\":\"src/Obsolete.cs\",\"mode\":\"100644\",\"type\":\"blob\",\"sha\":null}", tree.Body, StringComparison.Ordinal);

        RecordedRequest commit = h.Handler.Requests.Single(r => r.Method == HttpMethod.Post && r.Uri.AbsolutePath.EndsWith("/git/commits", StringComparison.Ordinal));
        Assert.Contains("AutoDev-Case: AD-2026-004211", commit.Body, StringComparison.Ordinal);
        Assert.Contains("AutoDev-Approved-By: m.chen@example.test", commit.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("\"author\"", commit.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("\"committer\"", commit.Body, StringComparison.Ordinal);
        Assert.Contains(WriterHarness.BaseSha, commit.Body, StringComparison.Ordinal);

        RecordedRequest token = h.Handler.Requests.First();
        Assert.Equal("{\"repositories\":[\"timekeeping-api\"]}", token.Body);
        Assert.Contains("\"ref\":\"refs/heads/autodev/AD-2026-004211/v1\"", h.Handler.Requests.Single(r => r.Uri.AbsolutePath.EndsWith("/git/refs", StringComparison.Ordinal)).Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACommitIsRecordedForTheOutboundPhiSweep()
    {
        // Finding HYG-2: the sweep re-scans every commit from its impl.changeset, so the Writer records each one.
        var h = new WriterHarness();
        bool created = false;
        h.WithGitData()
            .On(HttpMethod.Get, "AD-2026-004211", _ => StubHttpHandler.Response(created ? HttpStatusCode.OK : HttpStatusCode.NotFound,
                Golden.Fixture(created ? "github/ref-new-commit.json" : "github/not-found.json")))
            .On(HttpMethod.Post, "git/refs", _ => { created = true; return StubHttpHandler.Response(HttpStatusCode.Created, Golden.Fixture("github/ref-new-commit.json")); });
        CommitRequest request = await h.CommitRequestAsync();

        CommitResult result = await h.Activities.CreateBranchAndCommitAsync(request);

        var recorded = await h.Stores.Posts.ListAsync(TestStores.Tenant, DateTimeOffset.MinValue, DateTimeOffset.MaxValue, 0, 10, Ct);
        Data.Outbound.OutboundPost post = Assert.Single(recorded).Post;
        Assert.Equal((TestStores.CaseId, OutboundTarget.Commit, request.ChangesetRef, request.ChangesetRef.Sha256),
            (post.CaseId, post.Target, post.ContentRef, post.ContentSha256));
        Assert.Equal($"github:ssi-autodev/timekeeping-api@{result.CommitSha}", post.Location);
    }

    [Fact]
    public async Task ARetryReturnsTheRecordedCommitWithoutCallingGitHub()
    {
        var h = new WriterHarness();
        bool created = false;
        h.WithGitData()
            .On(HttpMethod.Get, "AD-2026-004211", _ => StubHttpHandler.Response(created ? HttpStatusCode.OK : HttpStatusCode.NotFound,
                Golden.Fixture(created ? "github/ref-new-commit.json" : "github/not-found.json")))
            .On(HttpMethod.Post, "git/refs", _ => { created = true; return StubHttpHandler.Response(HttpStatusCode.Created, Golden.Fixture("github/ref-new-commit.json")); });
        CommitRequest request = await h.CommitRequestAsync();
        CommitResult first = await h.Activities.CreateBranchAndCommitAsync(request);
        int calls = h.Handler.Requests.Count;

        CommitResult retry = await h.Activities.CreateBranchAndCommitAsync(request);

        Assert.Equal(first.CommitSha, retry.CommitSha);
        Assert.True(retry.AlreadyExisted);
        Assert.Equal(calls, h.Handler.Requests.Count);
    }

    [Fact]
    public async Task AMovedHeadIsHeadMismatchAndNothingIsPushed()
    {
        var h = new WriterHarness();
        h.WithGitData().On(HttpMethod.Get, "AD-2026-004211", HttpStatusCode.OK, Golden.Fixture("github/ref-moved.json"));

        var failure = await Assert.ThrowsAsync<ApplicationFailureException>(async () => await h.Activities.CreateBranchAndCommitAsync(await h.CommitRequestAsync()));

        Assert.Equal((ErrorTypes.HeadMismatch, true), (failure.ErrorType, failure.NonRetryable));
        Assert.DoesNotContain(h.Handler.Requests, r => r.Method == HttpMethod.Post && r.Uri.AbsolutePath.EndsWith("/git/commits", StringComparison.Ordinal));
        Assert.DoesNotContain(h.Handler.Requests, r => r.Method == HttpMethod.Patch || r.Method == HttpMethod.Delete);
    }

    [Fact]
    public async Task ANonFastForwardIsHeadMismatchAndNeverForced()
    {
        var h = new WriterHarness();
        h.WithGitData()
            .On(HttpMethod.Get, "AD-2026-004211", HttpStatusCode.OK, Golden.Fixture("github/ref-at-base.json"))
            .On(HttpMethod.Patch, "AD-2026-004211", (HttpStatusCode)422, Golden.Fixture("github/ref-not-fast-forward.json"));

        var failure = await Assert.ThrowsAsync<ApplicationFailureException>(async () => await h.Activities.CreateBranchAndCommitAsync(await h.CommitRequestAsync()));

        Assert.Equal(ErrorTypes.HeadMismatch, failure.ErrorType);
        RecordedRequest patch = Assert.Single(h.Handler.Requests, r => r.Method == HttpMethod.Patch);
        Assert.Contains("\"force\":false", patch.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(h.Handler.Requests, r => r.Body.Contains("\"force\":true", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AChangesetThatDoesNotApplyIsHeadMismatch()
    {
        var h = new WriterHarness();
        h.Handler.On(HttpMethod.Get, "contents/src/ShiftWindow.cs", HttpStatusCode.OK, Golden.Fixture("github/contents-shift-window-changed.json"));
        h.WithGitData().On(HttpMethod.Get, "AD-2026-004211", HttpStatusCode.NotFound, Golden.Fixture("github/not-found.json"));

        var failure = await Assert.ThrowsAsync<ApplicationFailureException>(async () => await h.Activities.CreateBranchAndCommitAsync(await h.CommitRequestAsync()));
        Assert.Equal(ErrorTypes.HeadMismatch, failure.ErrorType);
        Assert.DoesNotContain(h.Handler.Requests, r => r.Method == HttpMethod.Post && r.Uri.AbsolutePath.EndsWith("/git/commits", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ANewBranchMustStartAtThePinnedBase()
    {
        var h = new WriterHarness();
        h.WithGitData().On(HttpMethod.Get, "AD-2026-004211", HttpStatusCode.NotFound, Golden.Fixture("github/not-found.json"));
        var failure = await Assert.ThrowsAsync<ApplicationFailureException>(async () =>
            await h.Activities.CreateBranchAndCommitAsync(await h.CommitRequestAsync(expectedParent: "8888888888888888888888888888888888888888")));
        Assert.Equal(ErrorTypes.HeadMismatch, failure.ErrorType);
    }

    [Fact]
    public async Task K2FreezesThePush()
    {
        var h = new WriterHarness();
        await h.Stores.KillSwitches.EngageAsync(new KillSwitchEngagement(PauseLevel.K2, new KillSwitchScope(KillSwitchScopeKind.Repo, "ssi/timekeeping-api"), "drill",
            h.Stores.Time.GetUtcNow()), Ct);
        var failure = await Assert.ThrowsAsync<ApplicationFailureException>(async () => await h.Activities.CreateBranchAndCommitAsync(await h.CommitRequestAsync()));
        Assert.Equal(ErrorTypes.KillSwitchEngaged, failure.ErrorType);
        Assert.Empty(h.Handler.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, ErrorTypes.GitHubAuth)]
    [InlineData(HttpStatusCode.Forbidden, ErrorTypes.GitHubAuth)]
    [InlineData(HttpStatusCode.NotFound, ErrorTypes.GitHubNotFound)]
    [InlineData((HttpStatusCode)422, ErrorTypes.GitHubUnprocessable)]
    public void GitHubStatusesMapToNonRetryableTypes(HttpStatusCode status, string expected)
    {
        var response = new FakeResponse(status, "{\"message\":\"x\"}");
        ApiException exception = status switch
        {
            HttpStatusCode.Unauthorized => new AuthorizationException(response),
            HttpStatusCode.Forbidden => new ForbiddenException(response),
            HttpStatusCode.NotFound => new NotFoundException(response),
            _ => new ApiValidationException(response),
        };
        var failure = Assert.IsType<ApplicationFailureException>(GitHubErrors.Map(exception));
        Assert.Equal((expected, true), (failure.ErrorType, failure.NonRetryable));
    }

    [Fact]
    public void SecondaryRateLimitsWaitAtLeastSixtySeconds()
    {
        var response = new FakeResponse((HttpStatusCode)403, "{\"message\":\"You have exceeded a secondary rate limit\"}",
            new Dictionary<string, string> { ["Retry-After"] = "5" });
        var failure = Assert.IsType<ApplicationFailureException>(GitHubErrors.Map(new SecondaryRateLimitExceededException(response)));
        Assert.False(failure.NonRetryable);
        Assert.Equal(TimeSpan.FromSeconds(60), failure.NextRetryDelay);
    }

    [Fact]
    public void ServerErrorsStayRetryable()
    {
        var e = new ApiException("boom", HttpStatusCode.BadGateway);
        Assert.Same(e, GitHubErrors.Map(e));
    }
}

/// <summary>A minimal Octokit response for constructing API exceptions.</summary>
internal sealed class FakeResponse(HttpStatusCode status, string body, IReadOnlyDictionary<string, string>? headers = null) : IResponse
{
    public object Body => body;
    public IReadOnlyDictionary<string, string> Headers => headers ?? new Dictionary<string, string>();
    public ApiInfo ApiInfo => new(new Dictionary<string, Uri>(), [], [], "", new RateLimit(), TimeSpan.Zero);
    public HttpStatusCode StatusCode => status;
    public string ContentType => "application/json";
}
