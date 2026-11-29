using AutoDev.Sandbox.Protocol;

namespace AutoDev.Agents.Sandbox;

/// <summary>
/// The <c>sandboxd</c> RPCs an agent run uses (spec Sections 3.1, 5.3 and 5.4). Every request carries a
/// <see cref="CallContext"/> with the run token and attempt; <c>sandboxd</c> answers PERMISSION_DENIED for a bad token
/// and FAILED_PRECONDITION for an older attempt. Production is <see cref="GrpcSandboxGateway"/>; Local mode and tests
/// use <see cref="InMemorySandbox"/>.
/// </summary>
public interface ISandboxGateway
{
    Task<ReadFileReply> ReadFileAsync(ReadFileRequest request, CancellationToken ct);
    Task<ListDirReply> ListDirAsync(ListDirRequest request, CancellationToken ct);
    Task<SearchCodeReply> SearchCodeAsync(SearchCodeRequest request, CancellationToken ct);
    Task<TextReply> GitLogAsync(GitLogRequest request, CancellationToken ct);
    Task<TextReply> GitBlameAsync(GitBlameRequest request, CancellationToken ct);
    Task<TextReply> GitShowAsync(GitShowRequest request, CancellationToken ct);
    Task<TextReply> GitDiffAsync(GitDiffRequest request, CancellationToken ct);
    Task<WriteFileReply> WriteFileAsync(WriteFileRequest request, CancellationToken ct);
    Task<EditReply> EditAsync(EditRequest request, CancellationToken ct);
    Task<ExecReply> RunBuildAsync(RunBuildRequest request, CancellationToken ct);
    Task<RunTestsReply> RunTestsAsync(RunTestsRequest request, CancellationToken ct);
    Task<ExecReply> RunFormatAsync(RunFormatRequest request, CancellationToken ct);
    Task<ExecReply> RunCommandAsync(RunCommandRequest request, CancellationToken ct);
    Task<PatchReply> CaptureWorkspacePatchAsync(CapturePatchRequest request, CancellationToken ct);
}
