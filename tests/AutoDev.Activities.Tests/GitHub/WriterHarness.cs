using System.Net;
using System.Security.Cryptography;
using AutoDev.Activities.GitHubWriter;
using AutoDev.Activities.GitHubWriter.Api;
using AutoDev.Activities.Tests.TestKit;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Cases;
using AutoDev.GitHubApps;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AutoDev.Activities.Tests.GitHub;

/// <summary>The Writer wired to Octokit over a <see cref="StubHttpHandler"/> answering with recorded fixtures.</summary>
internal sealed class WriterHarness
{
    public const string BaseSha = "1111111111111111111111111111111111111111";
    public const string NewCommit = "cccccccccccccccccccccccccccccccccccccccc";
    public static readonly Uri Proxy = new("https://autodev-github-proxy.test/");
    public static readonly RepoId Target = new("ssi", "timekeeping-api");

    public WriterHarness(IGitHubWriteApi? api = null)
    {
        var app = new GitHubAppOptions
        {
            ClientId = "Iv1.test-writer",
            BaseAddress = Proxy,
            PrivateKeyPem = Rsa.ExportPkcs8PrivateKeyPem(),
            Installations = { ["ssi"] = 41, ["ssi-autodev"] = 42 },
        };
        Handler.On(HttpMethod.Post, "app/installations/", HttpStatusCode.Created, Golden.Fixture("github/access-token.json"));
        var signer = new PemGitHubAppJwtSigner(app.PrivateKeyPem);
        Api = api ?? new OctokitGitHubWriteApi(new GitHubClientFactory(app, new InstallationTokenProvider(app, signer, () => Handler, Stores.Time), () => Handler));
        Activities = new GitHubActivities(Api, Stores.Artifacts, Stores.Idempotency, Stores.Ledger, new TestDirectory(), Stores.KillSwitches, Stores.Posts,
            Options.Create(new GitHubWriterOptions { BotOrg = "ssi-autodev", Tenant = TestStores.Tenant, App = app }), Stores.Time,
            NullLogger<GitHubActivities>.Instance);
    }

    // Generated per run; never a stored key.
    private static readonly RSA Rsa = RSA.Create(2048);

    public TestStores Stores { get; } = new();
    public StubHttpHandler Handler { get; } = new();
    public IGitHubWriteApi Api { get; }
    public GitHubActivities Activities { get; }

    public async Task<CommitRequest> CommitRequestAsync(string expectedParent = BaseSha)
    {
        ArtifactRef changeset = await Stores.Writer.PutTextAsync(TestStores.Scope("40-implement"), "impl.changeset", "test", Golden.Fixture("github/changeset.diff"));
        DateTimeOffset now = Stores.Time.GetUtcNow();
        var lease = new RepoLease("repo/ssi/timekeeping-api", $"{TestStores.CaseId}:1", "lease-token", $"case/{TestStores.CaseId}", ["src/**"], now, now.AddHours(6));
        return new CommitRequest(TestStores.Scope("50-publish"), new RepoPin(Target, "main", BaseSha, now), "ssi-autodev",
            IdempotencyKeys.Branch(TestStores.CaseId, 1), changeset,
            new CommitTrailers(TestStores.CaseId, 1, "3f9a1c27b0d4e5f6", "oid-dokafor", ["oid-mchen"], "implementer/3.2.0 claude-opus-5-5 effort=high"),
            expectedParent, lease);
    }

    /// <summary>Routes shared by every commit scenario: commits, contents, blobs and trees.</summary>
    public StubHttpHandler WithGitData()
    {
        string fork = "repos/ssi-autodev/timekeeping-api/";
        return Handler
            .On(HttpMethod.Get, fork + "git/commits/" + BaseSha, HttpStatusCode.OK, Golden.Fixture("github/commit-base.json"))
            .On(HttpMethod.Get, fork + "git/commits/9999", HttpStatusCode.OK, Golden.Fixture("github/commit-moved.json"))
            .On(HttpMethod.Get, "contents/src/ShiftWindow.cs", HttpStatusCode.OK, Golden.Fixture("github/contents-shift-window.json"))
            .On(HttpMethod.Get, "contents/src/Obsolete.cs", HttpStatusCode.OK, Golden.Fixture("github/contents-obsolete.json"))
            .On(HttpMethod.Post, fork + "git/blobs", HttpStatusCode.Created, Golden.Fixture("github/blob-created.json"))
            .On(HttpMethod.Post, fork + "git/trees", HttpStatusCode.Created, Golden.Fixture("github/tree-created.json"))
            .On(HttpMethod.Post, fork + "git/commits", HttpStatusCode.Created, Golden.Fixture("github/commit-created.json"));
    }
}
