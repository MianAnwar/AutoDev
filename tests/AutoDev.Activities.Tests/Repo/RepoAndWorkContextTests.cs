using AutoDev.Activities.Integrations.Control;
using AutoDev.Activities.Integrations.GitHub;
using AutoDev.Activities.Integrations.Ingest;
using AutoDev.Activities.Integrations.Jira;
using AutoDev.Activities.Integrations.Repo;
using AutoDev.Activities.Integrations.WorkContext;
using AutoDev.Activities.Tests.TestKit;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Coordination;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AutoDev.Activities.Tests.Repo;

/// <summary>Leases, drift, path scopes and revision requests (spec Sections 4.6, 6.1, 8.5 and 10.2).</summary>
public sealed class RepoAndWorkContextTests
{
    private readonly TestStores _stores = new();
    private readonly FakeGitHubReader _github = new();
    private readonly FakeCoordinator _coordinator = new();
    private static readonly RepoId Repo = new("ssi", "timekeeping-api");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class FakeCoordinator : IRepoCoordinatorClient
    {
        public List<LeaseRequest> Acquired { get; } = [];
        public RepoLeaseView? View { get; set; }
        public Task AcquireAsync(LeaseRequest request, CancellationToken cancellationToken = default) { Acquired.Add(request); return Task.CompletedTask; }
        public Task<bool> ReleaseAsync(LeaseRelease release, CancellationToken cancellationToken = default) => Task.FromResult(View is not null);
        public Task<RepoLeaseView?> GetLeasesAsync(string coordinatorId, CancellationToken cancellationToken = default) => Task.FromResult(View);
    }

    private RepoActivities RepoActivities(ITokenSigner signer) => new(_coordinator, _github, [signer], _stores.Time, NullLogger<RepoActivities>.Instance);

    private WorkContextActivities WorkContext() => new(new FakeJiraClient(), _stores.ReadModel, _coordinator, _github, new TestDirectory(),
        new IngestActivities(new RawBodyReader(_stores.Blobs), _stores.Artifacts, _stores.Writer, _stores.Idempotency, _stores.Ledger, _stores.Guardrails, _stores.Time,
            NullLogger<IngestActivities>.Instance),
        _stores.Writer, Options.Create(new WorkContextOptions { BotOrg = "ssi-autodev" }));

    [Theory]
    [InlineData("src/**", "src/Timekeeping/ShiftWindow.cs", true)]
    [InlineData("src/*.cs", "src/a/b.cs", false)]
    [InlineData("tests/**/ShiftWindowTests.cs", "tests/ShiftWindowTests.cs", true)]
    [InlineData("README.md", "README.md", true)]
    public void GlobsMatchRepoPaths(string pattern, string path, bool expected) => Assert.Equal(expected, PathScope.Matches(pattern, path));

    [Fact]
    public void RevisionScopeMustBeASubsetOfTheApprovedScope()
    {
        string[] approved = ["src/Timekeeping.Domain/Shifts/**", "tests/Timekeeping.Domain.Tests/ShiftWindowTests.cs"];
        Assert.True(PathScope.IsSubset(["src/Timekeeping.Domain/Shifts/ShiftWindow.cs", "src/Timekeeping.Domain/Shifts/Dst/**"], approved));
        Assert.False(PathScope.IsSubset(["src/Timekeeping.Api/Program.cs"], approved));
        Assert.False(PathScope.IsSubset(["src/**"], approved));
        Assert.Equal(["src/Shared/**"], PathScope.Overlap(["src/Shared/**", "docs/a.md"], ["src/Shared/Time.cs"]));
    }

    [Fact]
    public void CodeOwnersLastMatchWins()
    {
        CodeOwners owners = CodeOwners.Parse("* @ssi/platform\n/src/Timekeeping.Domain/ @mchen @ssi/timekeeping-core\n*.md @docs-team\n");
        Assert.Equal(["mchen", "ssi/timekeeping-core"], owners.OwnersOf("src/Timekeeping.Domain/Shifts/ShiftWindow.cs"));
        Assert.Equal(["docs-team"], owners.OwnersOf("src/Timekeeping.Domain/README.md"));
        Assert.Equal(["ssi/platform"], owners.OwnersOf("build/ci.yml"));
    }

    [Fact]
    public async Task SignedLeaseGrantAndLossVerifyWithTheLeaseKeyOnly()
    {
        using EcdsaTokenSigner signer = EcdsaTokenSigner.Generate("lease-local", KeyPurpose.LeaseSignal);
        TrustedKeys keys = new(new LocalSigners([signer], _stores.Time).TrustedKeys);
        DateTimeOffset now = _stores.Time.GetUtcNow();
        var grant = new RepoLease("repo/ssi/timekeeping-api", $"{TestStores.CaseId}:1", "token-1", $"case/{TestStores.CaseId}", ["src/**"], now, now.AddHours(6));

        RepoLease signed = await RepoActivities(signer).SignLeaseGrantAsync(grant);
        LeaseLost lost = await RepoActivities(signer).SignLeaseLostAsync(new LeaseLost(grant.CoordinatorId, grant.LeaseId, grant.CaseWorkflowId, LeaseLostReason.Expired, now));

        Assert.Equal(EnvelopeCheck.Valid, SignalEnvelopes.Verify(signed, keys, now));
        Assert.Equal(EnvelopeCheck.Valid, SignalEnvelopes.Verify(lost, keys, now));
        Assert.NotEqual(EnvelopeCheck.Valid, SignalEnvelopes.Verify(signed with { Paths = ["**"] }, keys, now));
        using EcdsaTokenSigner wrongPurpose = EcdsaTokenSigner.Generate("dispatcher", KeyPurpose.SignalEnvelope);
        await Assert.ThrowsAsync<InvalidOperationException>(() => RepoActivities(wrongPurpose).SignLeaseGrantAsync(grant));
    }

    [Fact]
    public async Task DriftCountsOnlyScopedFiles()
    {
        var pin = new RepoPin(Repo, "main", "base1", _stores.Time.GetUtcNow());
        _github.Heads["ssi/timekeeping-api:main"] = "head2";
        _github.Comparisons["base1..head2"] = ["docs/a.md", "src/Timekeeping.Domain/Shifts/ShiftWindow.cs"];
        using EcdsaTokenSigner signer = EcdsaTokenSigner.Generate("lease-local", KeyPurpose.LeaseSignal);

        DriftResult scoped = await RepoActivities(signer).CheckBaseDriftAsync(new DriftCheckRequest(pin, ["src/Timekeeping.Domain/Shifts/**"]));
        DriftResult unscoped = await RepoActivities(signer).CheckBaseDriftAsync(new DriftCheckRequest(pin, ["src/Timekeeping.Api/**"]));

        Assert.Equal((true, "head2"), (scoped.Drifted, scoped.NewPin!.BaseSha));
        Assert.Equal(["src/Timekeeping.Domain/Shifts/ShiftWindow.cs"], scoped.ChangedScopedPaths);
        Assert.False(unscoped.Drifted);
    }

    [Theory]
    [InlineData("token-1", 1, true, null)]
    [InlineData("token-x", 1, false, "token_mismatch")]
    [InlineData("token-1", -1, false, "expired")]
    public async Task LeaseValidityChecksTokenAndExpiry(string token, int hours, bool valid, string? reason)
    {
        DateTimeOffset now = _stores.Time.GetUtcNow();
        _coordinator.View = new RepoLeaseView(Repo, [new LeaseRecord("L1", "case/x", ["src/**"], "token-1", now.AddHours(-1), now.AddHours(hours))], [], []);
        using EcdsaTokenSigner signer = EcdsaTokenSigner.Generate("lease-local", KeyPurpose.LeaseSignal);
        LeaseValidity result = await RepoActivities(signer).CheckRepoLeaseAsync(new LeaseValidityRequest("repo/ssi/timekeeping-api", "L1", token));
        Assert.Equal((valid, reason), (result.Valid, result.ReasonCode));
    }

    [Fact]
    public async Task ReviseCommentFromANonOwnerIsRejected()
    {
        DateTimeOffset push = _stores.Time.GetUtcNow();
        _github.IssueComments[77] = new GitHubComment(77, "dokafor", "/autodev revise please", push.AddMinutes(5));
        _github.CodeOwners = "/src/ @mchen\n";
        _github.PullRequestFiles[1488] = ["src/ShiftWindow.cs"];
        var pr = new PrRef(Repo, 1488);
        ReviewComments rejected = await WorkContext().CollectReviewCommentsAsync(new ReviewCommentsRequest(TestStores.Scope("60-review"), pr, 77, "dokafor", "sha", push));
        Assert.Equal((false, "not_eligible"), (rejected.Accepted, rejected.RejectionReason));

        ReviewComments early = await WorkContext().CollectReviewCommentsAsync(new ReviewCommentsRequest(TestStores.Scope("60-review"), pr, 77, "dokafor", "sha", push.AddHours(1)));
        Assert.Equal("before_last_push", early.RejectionReason);
    }

    [Fact]
    public async Task ReviseCommentFromATeamOwnerIngestsTheirThreadsThroughRedaction()
    {
        DateTimeOffset push = _stores.Time.GetUtcNow();
        _github.IssueComments[78] = new GitHubComment(78, "mchen", "/autodev revise handle DST fall-back", push.AddMinutes(5));
        _github.CodeOwners = "/src/ @ssi/timekeeping-core\n";
        _github.TeamMembers.Add("ssi/timekeeping-core:mchen");
        _github.PullRequestFiles[1488] = ["src/ShiftWindow.cs"];
        _github.ReviewComments[1488] =
        [
            new GitHubComment(1, "mchen", "Use the facility time zone, call (555) 234-7890 if unclear.", push.AddMinutes(2), "src/ShiftWindow.cs"),
            new GitHubComment(2, "mchen", "Old comment", push.AddMinutes(-10), "src/ShiftWindow.cs"),
            new GitHubComment(3, "someone", "Not from the requester", push.AddMinutes(3), "src/ShiftWindow.cs"),
        ];
        ReviewComments result = await WorkContext().CollectReviewCommentsAsync(
            new ReviewCommentsRequest(TestStores.Scope("60-review"), new PrRef(Repo, 1488), 78, "mchen", "sha", push));
        Assert.True(result.Accepted);
        Assert.Equal("oid-mchen", result.RequestedByOid);
        Assert.Equal(2, result.Threads.Count);
        Assert.Equal(1, result.Threads[1].EntityCounts["PHONE"]);
    }

    [Fact]
    public async Task RevisionRequestOutsideTheApprovedScopeIsRejected()
    {
        RevisionRequestResult result = await WorkContext().BuildRevisionRequestAsync(new RevisionBuildRequest(TestStores.Scope("60-review"), 1, "oid-mchen", "abc", [], [],
            ["src/Timekeeping.Api/Program.cs"], ["src/Timekeeping.Domain/**"]));
        Assert.Equal((false, "scope_not_subset"), (result.Accepted, result.RejectionReason));
        RevisionRequestResult ok = await WorkContext().BuildRevisionRequestAsync(new RevisionBuildRequest(TestStores.Scope("60-review"), 1, "oid-mchen", "abc", [], [],
            [], ["src/Timekeeping.Domain/**"]));
        Assert.True(ok.Accepted);
        Assert.Equal("revision.request", ok.RevisionRef!.Type);
    }

    [Fact]
    public async Task OverlapFindsLeasesClaimsAndPrsButNotTheCaseItself()
    {
        DateTimeOffset now = _stores.Time.GetUtcNow();
        _coordinator.View = new RepoLeaseView(Repo,
            [new LeaseRecord("L-other", "case/AD-2026-004300", ["src/Shared/**"], "t", now, now.AddHours(6)),
             new LeaseRecord("L-self", $"case/{TestStores.CaseId}", ["src/Shared/**"], "t", now, now.AddHours(6))],
            [], [new SoftClaim("case/AD-2026-004301", ["docs/**"], null, now)]);
        _github.OpenPullRequests.Add(new OpenPullRequest(1500, "ssi", "feature/x", ["src/Shared/Time.cs"]));
        _github.OpenPullRequests.Add(new OpenPullRequest(1488, "ssi-autodev", $"autodev/{TestStores.CaseId}/v1", ["src/Shared/Time.cs"]));

        OverlapReport report = await WorkContext().FindOverlappingWorkAsync(new OverlapRequest(TestStores.Scope("20-plan"), Repo, ["src/Shared/Time.cs"],
            new ArtifactRef("art_x", "sha", "intake.case_brief")));

        Assert.True(report.HasOverlap);
        Assert.Equal([(OverlapKind.OpenCase, "case/AD-2026-004300"), (OverlapKind.OpenPr, "ssi/timekeeping-api#1500")], report.Items.Select(i => (i.Kind, i.Ref)));
    }

    [Fact]
    public void SearchTermsAndSimilarityIgnoreStopWordsAndMasks()
    {
        Assert.Equal(0, TextSimilarity.Jaccard("the and for", "the and for"));
        Assert.True(TextSimilarity.Jaccard("Overnight shift window ends early", "overnight shift ends before start") >= 0.3);
        Assert.Equal("overnight window shift", TextSimilarity.SearchTerms("The overnight shift window", 3));
    }

    [Fact]
    public async Task LeaseRequestSignalsTheNamedCoordinator()
    {
        using EcdsaTokenSigner signer = EcdsaTokenSigner.Generate("lease-local", KeyPurpose.LeaseSignal);
        var request = new LeaseRequest(WorkflowIds.RepoCoordinator(Repo), Repo, $"case/{TestStores.CaseId}", IdempotencyKeys.LeaseId(TestStores.CaseId, 1), ["src/**"], _stores.Time.GetUtcNow());
        await RepoActivities(signer).RequestRepoLeaseAsync(request);
        Assert.Equal("repo/ssi/timekeeping-api", Assert.Single(_coordinator.Acquired).CoordinatorId);
        await Assert.ThrowsAsync<Temporalio.Exceptions.ApplicationFailureException>(() => RepoActivities(signer).RequestRepoLeaseAsync(request with { CoordinatorId = "repo/other/x" }));
    }
}
