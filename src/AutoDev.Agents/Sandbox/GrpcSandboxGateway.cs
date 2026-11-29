using AutoDev.Sandbox.Protocol;

namespace AutoDev.Agents.Sandbox;

/// <summary>The production gateway over the generated <c>sandboxd</c> gRPC client; every call passes the activity's token.</summary>
public sealed class GrpcSandboxGateway(Sandboxd.SandboxdClient client) : ISandboxGateway
{
    public async Task<ReadFileReply> ReadFileAsync(ReadFileRequest request, CancellationToken ct) => await client.ReadFileAsync(request, cancellationToken: ct);
    public async Task<ListDirReply> ListDirAsync(ListDirRequest request, CancellationToken ct) => await client.ListDirAsync(request, cancellationToken: ct);
    public async Task<SearchCodeReply> SearchCodeAsync(SearchCodeRequest request, CancellationToken ct) => await client.SearchCodeAsync(request, cancellationToken: ct);
    public async Task<TextReply> GitLogAsync(GitLogRequest request, CancellationToken ct) => await client.GitLogAsync(request, cancellationToken: ct);
    public async Task<TextReply> GitBlameAsync(GitBlameRequest request, CancellationToken ct) => await client.GitBlameAsync(request, cancellationToken: ct);
    public async Task<TextReply> GitShowAsync(GitShowRequest request, CancellationToken ct) => await client.GitShowAsync(request, cancellationToken: ct);
    public async Task<TextReply> GitDiffAsync(GitDiffRequest request, CancellationToken ct) => await client.GitDiffAsync(request, cancellationToken: ct);
    public async Task<WriteFileReply> WriteFileAsync(WriteFileRequest request, CancellationToken ct) => await client.WriteFileAsync(request, cancellationToken: ct);
    public async Task<EditReply> EditAsync(EditRequest request, CancellationToken ct) => await client.EditAsync(request, cancellationToken: ct);
    public async Task<ExecReply> RunBuildAsync(RunBuildRequest request, CancellationToken ct) => await client.RunBuildAsync(request, cancellationToken: ct);
    public async Task<RunTestsReply> RunTestsAsync(RunTestsRequest request, CancellationToken ct) => await client.RunTestsAsync(request, cancellationToken: ct);
    public async Task<ExecReply> RunFormatAsync(RunFormatRequest request, CancellationToken ct) => await client.RunFormatAsync(request, cancellationToken: ct);
    public async Task<ExecReply> RunCommandAsync(RunCommandRequest request, CancellationToken ct) => await client.RunCommandAsync(request, cancellationToken: ct);
    public async Task<PatchReply> CaptureWorkspacePatchAsync(CapturePatchRequest request, CancellationToken ct) => await client.CaptureWorkspacePatchAsync(request, cancellationToken: ct);
}
