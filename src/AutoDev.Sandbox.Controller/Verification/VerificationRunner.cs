using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Model;
using AutoDev.Data.Artifacts;
using AutoDev.Sandbox.Controller.Activities;
using AutoDev.Sandbox.Controller.Client;
using AutoDev.Sandbox.Controller.Lifecycle;
using AutoDev.Sandbox.Controller.Logging;
using AutoDev.Sandbox.Protocol;
using Google.Protobuf;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AutoDev.Sandbox.Controller.Verification;

/// <summary>
/// <c>verify-runner</c> (spec Sections 2.3 rows 17 and 26, 5.3 and 6.1): every run uses a fresh Verify-mode sandbox at the
/// pinned SHA, restored the same way as agent sandboxes, and is released afterwards.
/// <list type="bullet">
/// <item><c>ConfirmRepro</c>: base plus <c>repro.patch</c>; the repro test must fail 3 of 3 runs, by assertion. The run
/// filters on the test names the Reproducer submitted when it gave any (refusing names the patch does not add), and
/// otherwise on the tests the patch adds.</item>
/// <item><c>RunVerification</c>: base plus <c>impl.changeset</c> (plus the repro patch when the changeset lacks it); build and
/// tests with the base SHA's build-infrastructure files, except the approved option's planned <c>PackageVersion</c> entries
/// (<see cref="PlannedBuildFiles"/>); fail-to-pass; changed pre-existing assertions. Test failures are results, never
/// exceptions.</item>
/// </list>
/// </summary>
public sealed class VerificationRunner(
    SandboxLifecycle lifecycle,
    IArtifactStore artifacts,
    ArtifactWriter writer,
    IOptions<SandboxOptions> options,
    ILogger<VerificationRunner> logger)
{
    /// <summary>Build plus tests inside the 60-minute <c>VerificationRun</c> activity (spec Section 10.6).</summary>
    public const int VerifyTimeoutSeconds = 45 * 60;

    /// <summary>One repro test run.</summary>
    public const int ReproRunTimeoutSeconds = 10 * 60;

    /// <summary><c>ConfirmRepro</c>.</summary>
    public async Task<ReproConfirmation> ConfirmReproAsync(ReproConfirmRequest request, CancellationToken cancellationToken)
    {
        string patch = Encoding.UTF8.GetString(await artifacts.GetContentAsync(request.ReproPatchRef, cancellationToken));
        bool submitted = request.ReproTestNames.Count > 0;
        string? filter = submitted ? ReproTestSelector.FilterFor(request.ReproTestNames, patch) : ReproTestSelector.Filter(patch);
        int runs = Math.Clamp(request.Runs, 1, 5);
        var perRun = new List<object>();
        int failedRuns = 0;
        bool allByAssertion = true;

        if (filter is not null)
        {
            string runId = VerificationRunId("repro", request.Pin.BaseSha, request.ReproPatchRef.Sha256);
            await WithSandboxAsync(request.Scope, runId, request.Pin, request.ReproPatchRef, async session =>
            {
                for (int run = 1; run <= runs; run++)
                {
                    RunTestsReply reply = await ActivityScope.WithHeartbeatsAsync($"repro-run-{run}", ct =>
                        session.Client.RunTestsAsync(new RunTestsRequest { Context = session.Context(), Filter = filter, Limits = new ExecLimits { TimeoutSeconds = ReproRunTimeoutSeconds } },
                            cancellationToken: ct).ResponseAsync);
                    bool failed = reply.Total > 0 && reply.Failed > 0;
                    bool byAssertion = failed && reply.Failures.All(f => f.FailureKind == TestFailureKind.Assertion);
                    if (failed) failedRuns++;
                    allByAssertion &= byAssertion;
                    perRun.Add(new { run, total = reply.Total, failed = reply.Failed, byAssertion, timedOut = reply.Exec?.TimedOut ?? false });
                }
            }, cancellationToken);
        }

        bool reproduced = filter is not null && failedRuns == runs && allByAssertion;
        ReproStatus status = reproduced ? ReproStatus.Reproduced : ReproStatus.Unverified;
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 1,
            status = status.ToString(),
            repo = request.Pin.Repo.FullName(),
            sha = request.Pin.BaseSha,
            filter,
            filterSource = submitted ? "submitted" : "derived",
            reason = filter is null ? (submitted ? "invalid_test_names" : "no_test_found") : reproduced ? null : "not_failed_by_assertion_in_every_run",
            runs,
            failedRuns,
            failedByAssertion = reproduced,
            perRun,
        }, ArtifactJson.Options);
        ArtifactRef result = await writer.WriteAsync(request.Scope, ArtifactTypes.ReproResult, "ConfirmRepro", body, [request.ReproPatchRef], cancellationToken);
        return new ReproConfirmation(status, runs, failedRuns, reproduced, result);
    }

    /// <summary><c>RunVerification</c>.</summary>
    public async Task<VerificationResult> RunVerificationAsync(VerificationRequest request, CancellationToken cancellationToken)
    {
        string changeset = Encoding.UTF8.GetString(await artifacts.GetContentAsync(request.ChangesetRef, cancellationToken));
        byte[]? reproPatch = request.ReproPatchRef is null ? null : await artifacts.GetContentAsync(request.ReproPatchRef, cancellationToken);
        byte[]? option = request.ApprovedOptionRef is null ? null : await artifacts.GetContentAsync(request.ApprovedOptionRef, cancellationToken);
        string? reproFilter = reproPatch is null ? null : ReproTestSelector.Filter(Encoding.UTF8.GetString(reproPatch));
        IReadOnlyList<AssertionChange> assertions = AssertionChangeAnalyzer.Analyze(changeset, AssertionChangeAnalyzer.ParseExpected(option));
        IReadOnlyList<string> plannedBuildFiles = PlannedBuildFiles.Find(changeset, PlannedBuildFiles.NewDependencies(option));
        List<ArtifactRef> inputs = new[] { request.ChangesetRef, request.ReproPatchRef, request.ApprovedOptionRef }.OfType<ArtifactRef>().ToList();

        VerifyReply verify = new();
        bool reproApplied = false, failToPass = false;
        string runId = VerificationRunId("verify", request.Pin.BaseSha, request.ChangesetRef.Sha256);
        await WithSandboxAsync(request.Scope, runId, request.Pin, request.ChangesetRef, async session =>
        {
            if (reproPatch is not null)
            {
                // The Implementer usually keeps the repro test in its changeset; then the repro patch no longer applies.
                ApplyPatchReply applied = await session.Client.ApplyPatchAsync(new ApplyPatchRequest
                {
                    Context = session.Context(),
                    Patch = ByteString.CopyFrom(reproPatch),
                    PatchSha256 = Convert.ToHexStringLower(SHA256.HashData(reproPatch)),
                }, cancellationToken: cancellationToken);
                reproApplied = applied.Applied;
            }

            var verifyRequest = new VerifyRequest { Context = session.Context(), CollectTrx = true, CollectSarif = true, Limits = new ExecLimits { TimeoutSeconds = VerifyTimeoutSeconds } };
            verifyRequest.BuildInfrastructurePaths.AddRange(options.Value.BuildInfrastructurePaths);
            verifyRequest.BuildInfrastructurePaths.AddRange(plannedBuildFiles.Select(path => "!" + path));
            verify = await ActivityScope.WithHeartbeatsAsync("verify", ct => session.Client.VerifyAsync(verifyRequest, cancellationToken: ct).ResponseAsync);

            if (reproFilter is not null && verify.Build.ExitCode == 0)
            {
                RunTestsReply repro = await ActivityScope.WithHeartbeatsAsync("fail-to-pass", ct =>
                    session.Client.RunTestsAsync(new RunTestsRequest { Context = session.Context(), Filter = reproFilter, Limits = new ExecLimits { TimeoutSeconds = ReproRunTimeoutSeconds } },
                        cancellationToken: ct).ResponseAsync);
                failToPass = repro.Total > 0 && repro.Failed == 0 && repro.Exec.ExitCode == 0;
            }
        }, cancellationToken);

        var attachments = new List<ArtifactRef>();
        foreach (VerifyAttachment attachment in verify.Attachments)
            attachments.Add(await writer.WriteAsync(request.Scope, ArtifactTypes.VerifyAttachment, "RunVerification", attachment.Content.Memory, inputs, cancellationToken));

        bool buildPassed = verify.Build is { ExitCode: 0, TimedOut: false };
        RunTestsReply tests = verify.Tests ?? new RunTestsReply();
        bool testsPassed = buildPassed && tests.Failed == 0 && tests.Exec is { ExitCode: 0, TimedOut: false };
        bool infraChanged = verify.BuildInfrastructureDifferences.Count > 0;
        int unlisted = assertions.Count(a => !a.Listed);

        byte[] report = JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 1,
            repo = request.Pin.Repo.FullName(),
            sha = request.Pin.BaseSha,
            changeset = new { id = request.ChangesetRef.Id, sha256 = request.ChangesetRef.Sha256 },
            build = new { passed = buildPassed, exitCode = verify.Build?.ExitCode ?? -1, timedOut = verify.Build?.TimedOut ?? false, durationMs = verify.Build?.DurationMs ?? 0 },
            tests = new
            {
                passed = testsPassed,
                total = tests.Total,
                passedCount = tests.Passed,
                failed = tests.Failed,
                skipped = tests.Skipped,
                failures = tests.Failures.Select(f => new { name = f.Name, kind = f.FailureKind.ToString(), message = f.Message }),
            },
            buildInfrastructureDifferences = verify.BuildInfrastructureDifferences,
            plannedBuildFileChanges = plannedBuildFiles,
            reproPatchApplied = reproApplied,
            failToPass,
            changedExistingAssertions = assertions.Select(a => new { path = a.Path, removed = a.Removed, added = a.Added, listed = a.Listed }),
            unlistedAssertionChanges = unlisted,
            attachments = attachments.Select(a => new { id = a.Id, sha256 = a.Sha256 }),
        }, ArtifactJson.Options);
        ArtifactRef reportRef = await writer.WriteAsync(request.Scope, ArtifactTypes.VerifyReport, "RunVerification", report, inputs, cancellationToken);

        if (buildPassed && testsPassed && !infraChanged) ControllerLog.VerifyPassed(logger, tests.Total, failToPass);
        else ControllerLog.VerifyFailed(logger, buildPassed, tests.Failed, tests.Total, infraChanged);
        return new VerificationResult(buildPassed, testsPassed, tests.Total, tests.Failed, failToPass, infraChanged, assertions.Count, unlisted, reportRef, attachments);
    }

    /// <summary>A deterministic, label-safe run ID for a verification run: <c>vr_</c> plus 24 hex characters.</summary>
    public static string VerificationRunId(string kind, string baseSha, string inputSha256) =>
        "vr_" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{kind}|{baseSha}|{inputSha256}")))[..24];

    private async Task WithSandboxAsync(ArtifactScope scope, string runId, RepoPin pin, ArtifactRef patchRef, Func<SandboxdSession, Task> body, CancellationToken cancellationToken)
    {
        var sandboxRequest = new SandboxRequest(scope, runId, ActivityScope.Attempt, SandboxMode.Verify, pin, patchRef);
        SandboxLease lease = await ActivityScope.WithHeartbeatsAsync("acquire", ct => lifecycle.AcquireAsync(sandboxRequest, ct));
        try
        {
            await body(await lifecycle.OpenAsync(lease, cancellationToken));
        }
        finally
        {
            await lifecycle.ReleaseAsync(new SandboxReleaseRequest(scope.Tenant, scope.CaseId, lease.SandboxId), CancellationToken.None);
        }
    }
}
