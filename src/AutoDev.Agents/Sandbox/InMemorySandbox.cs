using System.Security.Cryptography;
using System.Text;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Security;
using AutoDev.Policy.Changesets;
using AutoDev.Policy.Paths;
using AutoDev.Sandbox.Protocol;
using Grpc.Core;

namespace AutoDev.Agents.Sandbox;

/// <summary>
/// An in-memory <c>sandboxd</c> for Local mode and tests. It enforces the same run-token and attempt rules as the real
/// daemon (PERMISSION_DENIED for a bad token, FAILED_PRECONDITION for an older attempt), keeps files in memory, and
/// lets tests script build, test and command results and slow tool calls. It runs nothing.
/// <see cref="InMemorySandboxBinder"/> binds it and rebuilds it for a retried attempt.
/// </summary>
public sealed class InMemorySandbox(byte[] runTokenKey) : ISandboxGateway, ISandboxGatewayFactory
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, string> _original = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _files = new(StringComparer.Ordinal);
    private string? _agentRunId;
    private string? _tokenHash;

    /// <summary>The highest bound attempt.</summary>
    public int BoundAttempt { get; private set; }

    /// <summary>Scripted <c>run_build</c> result.</summary>
    public Func<ExecReply> BuildResult { get; set; } = () => new ExecReply { ExitCode = 0, Stdout = "Build succeeded." };

    /// <summary>Scripted <c>run_tests</c> result.</summary>
    public Func<RunTestsRequest, RunTestsReply> TestResult { get; set; } =
        _ => new RunTestsReply { Exec = new ExecReply { ExitCode = 0 }, Total = 1, Passed = 1 };

    /// <summary>Scripted <c>run_command</c> result.</summary>
    public Func<RunCommandRequest, ExecReply> CommandResult { get; set; } = r => new ExecReply { ExitCode = 0, Stdout = string.Join(' ', r.Argv) };

    /// <summary>Awaited inside every execute call (tests use it to hold a long tool call open).</summary>
    public Func<CancellationToken, Task>? ExecuteDelay { get; set; }

    /// <summary>Seeds a file at the base SHA.</summary>
    public InMemorySandbox WithFile(string path, string content)
    {
        lock (_gate) { _original[path] = content; _files[path] = content; }
        return this;
    }

    /// <summary>The current content of a file, or null.</summary>
    public string? FileContent(string path) { lock (_gate) return _files.GetValueOrDefault(path); }

    /// <summary>Binds the pod to a run and attempt, as the controller does; an older attempt never replaces a newer one.</summary>
    public void Bind(string sandboxId, string agentRunId, int attempt)
    {
        lock (_gate) BindLocked(sandboxId, agentRunId, attempt);
    }

    /// <summary>
    /// Rebuilds the pod for a newer attempt, as the controller's re-acquire does: the base files plus
    /// <paramref name="patch"/>, bound to <paramref name="attempt"/>. Idempotent for (run, attempt). Returns
    /// <see cref="SandboxAttemptApi.StaleAttempt"/> when the pod is already bound to a newer attempt of the run.
    /// </summary>
    public string? Rebuild(string sandboxId, string agentRunId, int attempt, byte[]? patch)
    {
        lock (_gate)
        {
            if (agentRunId == _agentRunId && attempt <= BoundAttempt) return attempt == BoundAttempt ? null : SandboxAttemptApi.StaleAttempt;
            _files.Clear();
            foreach (var (path, content) in _original) _files[path] = content;
            if (patch is { Length: > 0 }) Apply(patch);
            BindLocked(sandboxId, agentRunId, attempt);
            return null;
        }
    }

    /// <inheritdoc />
    public ISandboxGateway For(SandboxLease lease) => this;

    public Task<ReadFileReply> ReadFileAsync(ReadFileRequest request, CancellationToken ct)
    {
        string content = Read(request.Context, request.Path);
        string[] lines = content.Split('\n');
        int start = Math.Max(1, request.StartLine);
        int end = Math.Min(lines.Length, Math.Min(request.EndLine <= 0 ? lines.Length : request.EndLine, start + 399));
        return Task.FromResult(new ReadFileReply
        {
            Content = string.Join('\n', lines.Skip(start - 1).Take(Math.Max(0, end - start + 1))),
            StartLine = start, EndLine = end, TotalLines = lines.Length, FileSha256 = Sha(content),
        });
    }

    public Task<ListDirReply> ListDirAsync(ListDirRequest request, CancellationToken ct)
    {
        Check(request.Context);
        string prefix = request.Path.TrimEnd('/') is { Length: > 0 } p && p != "." ? p + "/" : "";
        var reply = new ListDirReply();
        lock (_gate)
            foreach (string name in _files.Keys.Where(f => f.StartsWith(prefix, StringComparison.Ordinal))
                         .Select(f => f[prefix.Length..]).Select(r => r.Contains('/') ? r[..(r.IndexOf('/') + 1)] : r).Distinct().Order(StringComparer.Ordinal))
                reply.Entries.Add(new DirEntry { Name = name.TrimEnd('/'), IsDirectory = name.EndsWith('/') });
        return Task.FromResult(reply);
    }

    public Task<SearchCodeReply> SearchCodeAsync(SearchCodeRequest request, CancellationToken ct)
    {
        Check(request.Context);
        var reply = new SearchCodeReply();
        lock (_gate)
            foreach (var (path, content) in _files.Where(f => string.IsNullOrEmpty(request.PathGlob) || Glob.IsMatch(request.PathGlob, f.Key)).OrderBy(f => f.Key, StringComparer.Ordinal))
            {
                string[] lines = content.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                    if (lines[i].Contains(request.Query, StringComparison.Ordinal)) reply.Hits.Add(new SearchHit { Path = path, Line = i + 1, Text = lines[i] });
            }
        return Task.FromResult(reply);
    }

    public Task<TextReply> GitLogAsync(GitLogRequest request, CancellationToken ct) => NoHistory(request.Context);
    public Task<TextReply> GitBlameAsync(GitBlameRequest request, CancellationToken ct) => NoHistory(request.Context);
    public Task<TextReply> GitShowAsync(GitShowRequest request, CancellationToken ct) => NoHistory(request.Context);

    public Task<TextReply> GitDiffAsync(GitDiffRequest request, CancellationToken ct)
    {
        Check(request.Context);
        lock (_gate) return Task.FromResult(new TextReply { Text = Encoding.UTF8.GetString(Patch()) });
    }

    public Task<WriteFileReply> WriteFileAsync(WriteFileRequest request, CancellationToken ct)
    {
        Check(request.Context);
        lock (_gate) _files[request.Path] = request.Content;
        return Task.FromResult(new WriteFileReply { FileSha256 = Sha(request.Content) });
    }

    public Task<EditReply> EditAsync(EditRequest request, CancellationToken ct)
    {
        Check(request.Context);
        lock (_gate)
        {
            _files.TryGetValue(request.Path, out string? current);
            if (request.ExpectedFileSha256.Length > 0 && current is not null && Sha(current) != request.ExpectedFileSha256)
                return Task.FromResult(new EditReply { Stale = true, Output = "stale: the file changed since you read it" });
            string? updated = request.Command switch
            {
                EditCommand.View => current,
                EditCommand.Create => request.FileText,
                EditCommand.StrReplace when current is not null && Count(current, request.OldStr) == 1 => current.Replace(request.OldStr, request.NewStr, StringComparison.Ordinal),
                EditCommand.Insert when current is not null => InsertAt(current, request.InsertLine, request.NewStr),
                _ => null,
            };
            if (updated is null) return Task.FromResult(new EditReply { Output = "error: no unique match or no such file" });
            if (request.Command != EditCommand.View) _files[request.Path] = updated;
            return Task.FromResult(new EditReply { Output = request.Command == EditCommand.View ? updated : "ok", FileSha256 = Sha(updated) });
        }
    }

    public async Task<ExecReply> RunBuildAsync(RunBuildRequest request, CancellationToken ct) { await ExecuteAsync(request.Context, ct); return BuildResult(); }
    public async Task<RunTestsReply> RunTestsAsync(RunTestsRequest request, CancellationToken ct) { await ExecuteAsync(request.Context, ct); return TestResult(request); }
    public async Task<ExecReply> RunFormatAsync(RunFormatRequest request, CancellationToken ct) { await ExecuteAsync(request.Context, ct); return new ExecReply { ExitCode = 0 }; }
    public async Task<ExecReply> RunCommandAsync(RunCommandRequest request, CancellationToken ct) { await ExecuteAsync(request.Context, ct); return CommandResult(request); }

    public Task<PatchReply> CaptureWorkspacePatchAsync(CapturePatchRequest request, CancellationToken ct)
    {
        Check(request.Context);
        lock (_gate)
        {
            byte[] patch = Patch();
            return Task.FromResult(new PatchReply { Patch = Google.Protobuf.ByteString.CopyFrom(patch), PatchSha256 = Convert.ToHexStringLower(SHA256.HashData(patch)) });
        }
    }

    private async Task ExecuteAsync(CallContext context, CancellationToken ct)
    {
        Check(context);
        if (ExecuteDelay is { } delay) await delay(ct);
        Check(context);
    }

    private Task<TextReply> NoHistory(CallContext context)
    {
        Check(context);
        return Task.FromResult(new TextReply { Text = "(the in-memory sandbox has no git history)" });
    }

    private string Read(CallContext context, string path)
    {
        Check(context);
        lock (_gate) return _files.TryGetValue(path, out string? content) ? content : throw new RpcException(new Status(StatusCode.NotFound, "no such file"));
    }

    private void Check(CallContext context)
    {
        lock (_gate)
        {
            if (_tokenHash is null || context.AgentRunId != _agentRunId || !SandboxRunTokens.Matches(context.RunToken, _tokenHash))
            {
                if (context.Attempt < BoundAttempt) throw new RpcException(new Status(StatusCode.FailedPrecondition, "attempt superseded"));
                throw new RpcException(new Status(StatusCode.PermissionDenied, "bad run token"));
            }
        }
    }

    // Changed files as full-file git hunks, parseable by UnifiedDiffParser.
    private byte[] Patch()
    {
        var diff = new StringBuilder();
        foreach (string path in Changed())
        {
            bool added = !_original.ContainsKey(path);
            string[] oldLines = added ? [] : _original[path].Split('\n');
            string[] newLines = _files[path].Split('\n');
            diff.Append($"diff --git a/{path} b/{path}\n");
            if (added) diff.Append("new file mode 100644\n");
            diff.Append(added ? "--- /dev/null\n" : $"--- a/{path}\n").Append($"+++ b/{path}\n");
            diff.Append($"@@ -{(added ? 0 : 1)},{oldLines.Length} +1,{newLines.Length} @@\n");
            foreach (string line in oldLines) diff.Append('-').Append(line).Append('\n');
            foreach (string line in newLines) diff.Append('+').Append(line).Append('\n');
        }
        return Encoding.UTF8.GetBytes(diff.ToString());
    }

    private void BindLocked(string sandboxId, string agentRunId, int attempt)
    {
        if (agentRunId != _agentRunId) BoundAttempt = 0;
        _agentRunId = agentRunId;
        BoundAttempt = Math.Max(BoundAttempt, attempt);
        _tokenHash = SandboxRunTokens.Hash(SandboxRunTokens.Derive(runTokenKey, sandboxId, agentRunId, BoundAttempt));
    }

    private IEnumerable<string> Changed() =>
        _files.Where(f => !_original.TryGetValue(f.Key, out string? before) || before != f.Value).Select(f => f.Key).Order(StringComparer.Ordinal).ToList();

    private void Apply(byte[] patch)
    {
        foreach (DiffFile file in UnifiedDiffParser.Parse(Encoding.UTF8.GetString(patch)).Files)
            _files[file.Path] = string.Join('\n', file.Added.Select(l => l.Text));
    }

    private static string InsertAt(string content, int line, string text)
    {
        var lines = content.Split('\n').ToList();
        lines.Insert(Math.Clamp(line, 0, lines.Count), text);
        return string.Join('\n', lines);
    }

    private static int Count(string text, string value) =>
        value.Length == 0 ? 0 : (text.Length - text.Replace(value, "", StringComparison.Ordinal).Length) / value.Length;

    private static string Sha(string content) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
}
