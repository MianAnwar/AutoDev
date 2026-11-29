using System.Text;
using AutoDev.Sandbox.Daemon.Execution;
using AutoDev.Sandbox.Daemon.Git;
using AutoDev.Sandbox.Daemon.Security;
using AutoDev.Sandbox.Daemon.Workspace;
using AutoDev.Sandbox.Protocol;
using Google.Protobuf;
using Grpc.Core;
using Microsoft.Extensions.Logging;

namespace AutoDev.Sandbox.Daemon.Services;

/// <summary>
/// The <c>sandboxd</c> gRPC service (spec Sections 3.1, 5.3 and 5.4; <c>sandboxd.proto</c>). Every call is checked in
/// this order: caller identity (controller-only RPCs need the controller's mTLS identity), the bound run, attempt and
/// token (<see cref="RunBinding"/>), then the workspace mode (<see cref="WorkspaceModePolicy"/>). Calls touching the
/// workspace run one at a time. Registered as a singleton so the lock and binding are per pod. <c>Bind</c> hands the
/// PHI-fixture deny-list to <see cref="PathGuard"/>, and a refusal it causes is logged as <c>sandbox.phi_fixture_denied</c>
/// (finding HYG-1).
/// </summary>
public sealed class SandboxdService(
    RunBinding binding,
    CallerIdentity callers,
    WorkspaceFiles files,
    CodeSearch search,
    PathGuard guard,
    WorkspaceGit git,
    ToolRunner tools,
    EgressProbe egress,
    ILogger<SandboxdService> logger) : Sandboxd.SandboxdBase
{
    /// <summary>A verification attachment is capped at 8 MB.</summary>
    public const int MaxAttachmentBytes = 8 * 1024 * 1024;

    private readonly SemaphoreSlim _workspace = new(1, 1);

    /// <inheritdoc />
    public override Task<BindReply> Bind(BindRequest request, ServerCallContext context) => Guard(nameof(Bind), () =>
    {
        callers.RequireController(context);
        int attempt = binding.Bind(request);
        IReadOnlyList<string> denied = binding.Current!.DeniedReadGlobs;
        guard.DenyReads(denied);
        SandboxdLog.Bound(logger, request.Context.SandboxId, attempt, request.Mode.ToString(), denied.Count);
        return Task.FromResult(new BindReply { BoundAttempt = attempt });
    });

    /// <inheritdoc />
    public override Task<MaterializeReply> Materialize(MaterializeRequest request, ServerCallContext context) =>
        Controller(request.Context, context, nameof(Materialize), async (_, ct) =>
        {
            MaterializeReply reply = await git.MaterializeAsync(request, ct);
            SandboxdLog.Materialized(logger, reply.HeadSha, reply.Files);
            return reply;
        });

    /// <inheritdoc />
    public override Task<ApplyPatchReply> ApplyPatch(ApplyPatchRequest request, ServerCallContext context) =>
        Controller(request.Context, context, nameof(ApplyPatch), (_, ct) => git.ApplyPatchAsync(request, ct));

    /// <inheritdoc />
    public override Task<ExecReply> Restore(RestoreRequest request, ServerCallContext context) =>
        Controller(request.Context, context, nameof(Restore), async (_, ct) =>
            Logged(nameof(Restore), "dotnet", await tools.RestoreAsync(request.LockedMode, ExecLimitsPolicy.Clamp(request.Limits, ExecLimitsPolicy.RestoreMax), ct)).ToReply());

    /// <inheritdoc />
    public override Task<StatusReply> Status(StatusRequest request, ServerCallContext context) => Guard(nameof(Status), async () =>
    {
        callers.RequireKnown(context);
        if (binding.Current is null) return new StatusReply { SandboxId = request.Context?.SandboxId ?? "" };
        BoundRun bound = binding.Authorize(request.Context);
        return new StatusReply
        {
            SandboxId = request.Context.SandboxId,
            AgentRunId = bound.AgentRunId,
            BoundAttempt = bound.Attempt,
            Mode = bound.Mode,
            HeadSha = git.HeadSha ?? "",
            EgressLocked = await egress.IsLockedAsync(context.CancellationToken),
            ExpiresUnixSeconds = bound.ExpiresAt.ToUnixTimeSeconds(),
        };
    });

    /// <inheritdoc />
    public override Task<ReadFileReply> ReadFile(ReadFileRequest request, ServerCallContext context) =>
        Tool(request.Context, context, SandboxOperation.Read, nameof(ReadFile), (_, _) => Task.FromResult(files.ReadFile(request)));

    /// <inheritdoc />
    public override Task<ListDirReply> ListDir(ListDirRequest request, ServerCallContext context) =>
        Tool(request.Context, context, SandboxOperation.Read, nameof(ListDir), (_, _) => Task.FromResult(files.ListDir(request)));

    /// <inheritdoc />
    public override Task<SearchCodeReply> SearchCode(SearchCodeRequest request, ServerCallContext context) =>
        Tool(request.Context, context, SandboxOperation.Read, nameof(SearchCode), (_, ct) => search.SearchAsync(request, ct));

    /// <inheritdoc />
    public override Task<TextReply> GitLog(GitLogRequest request, ServerCallContext context) =>
        Tool(request.Context, context, SandboxOperation.Read, nameof(GitLog), (_, ct) => git.LogAsync(request.Path, request.MaxCount, ct));

    /// <inheritdoc />
    public override Task<TextReply> GitBlame(GitBlameRequest request, ServerCallContext context) =>
        Tool(request.Context, context, SandboxOperation.Read, nameof(GitBlame), (_, ct) => git.BlameAsync(request.Path, request.StartLine, request.EndLine, ct));

    /// <inheritdoc />
    public override Task<TextReply> GitShow(GitShowRequest request, ServerCallContext context) =>
        Tool(request.Context, context, SandboxOperation.Read, nameof(GitShow), (_, ct) => git.ShowAsync(request.Sha, request.Path, ct));

    /// <inheritdoc />
    public override Task<TextReply> GitDiff(GitDiffRequest request, ServerCallContext context) =>
        Tool(request.Context, context, SandboxOperation.Read, nameof(GitDiff), (_, ct) => git.DiffAsync(request.Paths, ct));

    /// <inheritdoc />
    public override Task<WriteFileReply> WriteFile(WriteFileRequest request, ServerCallContext context) =>
        Tool(request.Context, context, SandboxOperation.WriteFile, nameof(WriteFile), (bound, _) => Task.FromResult(files.WriteFile(request, bound.WritableGlobs)));

    /// <inheritdoc />
    public override Task<EditReply> Edit(EditRequest request, ServerCallContext context)
    {
        SandboxOperation operation = request.Command == EditCommand.View ? SandboxOperation.Read : SandboxOperation.Edit;
        return Tool(request.Context, context, operation, nameof(Edit), (bound, _) => Task.FromResult(files.Edit(request, bound.WritableGlobs)));
    }

    /// <inheritdoc />
    public override Task<ExecReply> RunBuild(RunBuildRequest request, ServerCallContext context) =>
        Tool(request.Context, context, SandboxOperation.RunBuild, nameof(RunBuild), async (_, ct) =>
            Logged(nameof(RunBuild), "dotnet", await tools.BuildAsync(ExecLimitsPolicy.Clamp(request.Limits, ExecLimitsPolicy.BuildMax), ct)).ToReply());

    /// <inheritdoc />
    public override Task<RunTestsReply> RunTests(RunTestsRequest request, ServerCallContext context) =>
        Tool(request.Context, context, SandboxOperation.RunTests, nameof(RunTests), async (_, ct) =>
        {
            TestRun run = await tools.TestAsync(request.Filter, ExecLimitsPolicy.Clamp(request.Limits, ExecLimitsPolicy.BuildMax), ct);
            Logged(nameof(RunTests), "dotnet", run.Exec);
            return ToTestsReply(run);
        });

    /// <inheritdoc />
    public override Task<ExecReply> RunFormat(RunFormatRequest request, ServerCallContext context) =>
        Tool(request.Context, context, SandboxOperation.RunFormat, nameof(RunFormat), async (_, ct) =>
            Logged(nameof(RunFormat), "dotnet", await tools.FormatAsync(ExecLimitsPolicy.Clamp(request.Limits, ExecLimitsPolicy.BuildMax), ct)).ToReply());

    /// <inheritdoc />
    public override Task<ExecReply> RunCommand(RunCommandRequest request, ServerCallContext context) =>
        Tool(request.Context, context, SandboxOperation.RunCommand, nameof(RunCommand), async (_, ct) =>
        {
            IReadOnlyList<string> argv = request.Argv;
            if (CommandAllowlist.Check(argv) is { } reason) throw RpcErrors.Denied(reason);
            ResolvedPath directory = files.ResolveDirectory(request.WorkingDirectory);
            argv = CommandReadGuard.Apply(argv, directory, guard);
            ExecResult result = await tools.RunCommandAsync(argv, directory.FullPath, ExecLimitsPolicy.Clamp(request.Limits, ExecLimitsPolicy.CommandMax), ct);
            return Logged(nameof(RunCommand), argv[0], result).ToReply();
        });

    /// <inheritdoc />
    public override Task<PatchReply> CaptureWorkspacePatch(CapturePatchRequest request, ServerCallContext context) =>
        Tool(request.Context, context, SandboxOperation.CapturePatch, nameof(CaptureWorkspacePatch), (bound, ct) => git.CapturePatchAsync(bound.WritableGlobs, ct));

    /// <inheritdoc />
    public override Task<ChangesetReply> ExtractChangeset(ExtractChangesetRequest request, ServerCallContext context) =>
        Tool(request.Context, context, SandboxOperation.ExtractChangeset, nameof(ExtractChangeset), (bound, ct) => git.ExtractChangesetAsync(bound.WritableGlobs, ct));

    /// <inheritdoc />
    public override Task<VerifyReply> Verify(VerifyRequest request, ServerCallContext context) =>
        Tool(request.Context, context, SandboxOperation.Verify, nameof(Verify), (_, ct) => VerifyAsync(request, ct));

    private async Task<VerifyReply> VerifyAsync(VerifyRequest request, CancellationToken cancellationToken)
    {
        if (request.BuildInfrastructurePaths.Any(p => p.StartsWith('!') ? !WorkspaceGit.IsKeptPath(p) : !GlobMatcher.IsValidPattern(p)))
            throw RpcErrors.Invalid("Invalid build_infrastructure_paths");
        EffectiveLimits limits = ExecLimitsPolicy.Clamp(request.Limits, ExecLimitsPolicy.VerifyMax);
        var reply = new VerifyReply();
        reply.BuildInfrastructureDifferences.AddRange(await git.RestoreBuildInfrastructureAsync(request.BuildInfrastructurePaths, cancellationToken));

        ExecResult build = Logged(nameof(Verify), "dotnet", await tools.BuildAsync(limits, cancellationToken));
        reply.Build = build.ToReply();
        reply.Attachments.Add(Attachment("build.log", "text/plain", Encoding.UTF8.GetBytes(build.Stdout + "\n" + build.Stderr)));
        if (build.ExitCode == 0)
        {
            TestRun run = await tools.TestAsync(request.TestFilter, limits, cancellationToken);
            Logged(nameof(Verify), "dotnet", run.Exec);
            reply.Tests = ToTestsReply(run);
            if (request.CollectTrx)
                for (int i = 0; i < run.TrxFiles.Count; i++)
                    reply.Attachments.Add(Attachment($"results-{i + 1}.trx", "application/xml", await ReadCappedAsync(run.TrxFiles[i], cancellationToken)));
        }
        else
        {
            reply.Tests = new RunTestsReply { Exec = build.ToReply() };
            reply.Tests.Failures.Add(new TestCaseResult { Name = "build", FailureKind = TestFailureKind.Build, Message = Tail(build.Stdout) });
        }
        // TODO(spec §6.1): SARIF attachments (collect_sarif) need a per-project ErrorLog location; none are produced yet.
        SandboxdLog.Verified(logger, build.ExitCode, reply.Tests.Failed, reply.Tests.Total, reply.BuildInfrastructureDifferences.Count);
        return reply;
    }

    private static RunTestsReply ToTestsReply(TestRun run)
    {
        var reply = new RunTestsReply
        {
            Exec = run.Exec.ToReply(),
            Total = run.Summary.Total,
            Passed = run.Summary.Passed,
            Failed = run.Summary.Failed,
            Skipped = run.Summary.Skipped,
        };
        reply.Failures.AddRange(run.Summary.Failures);
        // No TRX at all: the run never got to execute tests (build error, timeout or a crash).
        if (run.Summary.Total == 0 && (run.Exec.ExitCode != 0 || run.Exec.TimedOut))
        {
            TestFailureKind kind = run.Exec.TimedOut ? TestFailureKind.Timeout : TestFailureKind.Build;
            reply.Failures.Add(new TestCaseResult { Name = "run", FailureKind = kind, Message = Tail(run.Exec.Stdout) });
        }
        return reply;
    }

    private Task<T> Controller<T>(CallContext? callContext, ServerCallContext context, string rpc, Func<BoundRun, CancellationToken, Task<T>> body) =>
        Guard(rpc, () =>
        {
            callers.RequireController(context);
            return Locked(binding.Authorize(callContext), context.CancellationToken, body);
        });

    private Task<T> Tool<T>(CallContext? callContext, ServerCallContext context, SandboxOperation operation, string rpc, Func<BoundRun, CancellationToken, Task<T>> body) =>
        Guard(rpc, () =>
        {
            callers.RequireKnown(context);
            BoundRun bound = binding.Authorize(callContext);
            if (!WorkspaceModePolicy.Allows(bound.Mode, operation)) throw RpcErrors.Precondition("Not allowed in this workspace mode");
            return Locked(bound, context.CancellationToken, body);
        });

    private async Task<T> Locked<T>(BoundRun bound, CancellationToken cancellationToken, Func<BoundRun, CancellationToken, Task<T>> body)
    {
        await _workspace.WaitAsync(cancellationToken);
        try
        {
            return await body(bound, cancellationToken);
        }
        finally
        {
            _workspace.Release();
        }
    }

    private async Task<T> Guard<T>(string rpc, Func<Task<T>> body)
    {
        try
        {
            return await body();
        }
        catch (RpcException e) when (RpcErrors.IsPhiFixture(e))
        {
            SandboxdLog.PhiFixtureDenied(logger, rpc, "refused", 1);
            throw;
        }
        catch (RpcException e) when (e.StatusCode is StatusCode.PermissionDenied or StatusCode.FailedPrecondition)
        {
            SandboxdLog.CallRejected(logger, rpc, e.StatusCode.ToString());
            throw;
        }
    }

    private ExecResult Logged(string rpc, string argv0, ExecResult result)
    {
        SandboxdLog.Exec(logger, rpc, argv0, result.ExitCode, result.TimedOut, result.DurationMs);
        return result;
    }

    private static VerifyAttachment Attachment(string name, string mediaType, byte[] content)
    {
        byte[] capped = content.Length > MaxAttachmentBytes ? content[..MaxAttachmentBytes] : content;
        return new VerifyAttachment { Name = name, MediaType = mediaType, Content = ByteString.CopyFrom(capped), Sha256 = TextFile.Sha256(capped) };
    }

    private static async Task<byte[]> ReadCappedAsync(string path, CancellationToken cancellationToken)
    {
        await using FileStream stream = File.OpenRead(path);
        var buffer = new byte[Math.Min(stream.Length, MaxAttachmentBytes)];
        await stream.ReadExactlyAsync(buffer, cancellationToken);
        return buffer;
    }

    private static string Tail(string text) => text.Length > TrxParser.MaxMessageChars ? text[^TrxParser.MaxMessageChars..] : text;
}
