using System.Text;
using AutoDev.Agents.Sandbox;
using AutoDev.Contracts.Catalog;
using AutoDev.Policy.Evaluation;
using AutoDev.Policy.Paths;
using AutoDev.Sandbox.Protocol;

namespace AutoDev.Agents.Tools;

/// <summary>
/// Maps an allowed tool call to its <c>sandboxd</c> RPC (spec Sections 5.3 and 5.4) and renders the reply as capped
/// text (30,000 characters, windowed reads of at most 400 lines, parsed test results). It tracks file hashes from
/// reads so editor writes carry <c>expected_file_sha256</c> and stale edits are rejected. Search hits in PHI fixtures are
/// dropped before the model sees them, whatever <c>sandboxd</c> returned (finding HYG-1).
/// </summary>
public sealed class ToolDispatcher(ISandboxGateway sandbox, Func<CallContext> context, PathPolicy paths)
{
    private readonly Dictionary<string, string> _knownSha = new(StringComparer.Ordinal);

    /// <summary>Executes one sandbox tool.</summary>
    public async Task<ToolExecution> ExecuteAsync(string tool, ToolInput input, CancellationToken ct)
    {
        switch (tool)
        {
            case ToolNames.ReadFile:
            {
                int start = Math.Max(1, input.Int("startLine") ?? 1);
                int end = Math.Min(input.Int("endLine") ?? start + AgentCatalog.ReadFileMaxLines - 1, start + AgentCatalog.ReadFileMaxLines - 1);
                ReadFileReply reply = await sandbox.ReadFileAsync(new ReadFileRequest { Context = context(), Path = input.String("path"), StartLine = start, EndLine = end }, ct);
                _knownSha[input.String("path")!] = reply.FileSha256;
                return Text($"{input.String("path")} lines {reply.StartLine}-{reply.EndLine} of {reply.TotalLines}\n{reply.Content}");
            }
            case ToolNames.ListDir:
            {
                ListDirReply reply = await sandbox.ListDirAsync(new ListDirRequest { Context = context(), Path = input.String("path") ?? "" }, ct);
                return Text(string.Join('\n', reply.Entries.Select(e => e.IsDirectory ? e.Name + "/" : e.Name)) + (reply.Truncated ? "\n[truncated]" : ""));
            }
            case ToolNames.SearchCode:
            {
                SearchCodeReply reply = await sandbox.SearchCodeAsync(new SearchCodeRequest
                    { Context = context(), Query = input.String("query"), PathGlob = input.String("pathGlob") ?? "", MaxResults = 200 }, ct);
                IEnumerable<SearchHit> hits = reply.Hits.Where(h => RepoPaths.Normalize(h.Path) is { } path && !paths.IsPhiFixtureOrDirectory(path));
                return Text(string.Join('\n', hits.Select(h => $"{h.Path}:{h.Line}: {h.Text}")) + (reply.Truncated ? "\n[truncated]" : ""));
            }
            case ToolNames.GitLog:
                return Text((await sandbox.GitLogAsync(new GitLogRequest { Context = context(), Path = input.String("path"), MaxCount = Math.Clamp(input.Int("n") ?? 10, 1, 50) }, ct)).Text);
            case ToolNames.GitBlame:
                return Text((await sandbox.GitBlameAsync(new GitBlameRequest
                    { Context = context(), Path = input.String("path"), StartLine = input.Int("startLine") ?? 1, EndLine = input.Int("endLine") ?? 1 }, ct)).Text);
            case ToolNames.GitShow:
                return Text((await sandbox.GitShowAsync(new GitShowRequest { Context = context(), Sha = input.String("sha"), Path = input.String("path") }, ct)).Text);
            case ToolNames.GitDiff:
            {
                var request = new GitDiffRequest { Context = context() };
                request.Paths.Add(input.Strings("paths"));
                return Text((await sandbox.GitDiffAsync(request, ct)).Text);
            }
            case ToolNames.WriteTestFile:
            {
                WriteFileReply reply = await sandbox.WriteFileAsync(new WriteFileRequest { Context = context(), Path = input.String("path"), Content = input.String("content") }, ct);
                _knownSha[input.String("path")!] = reply.FileSha256;
                return new ToolExecution($"wrote {input.String("path")}", false, WorkspaceChanged: true);
            }
            case ToolNames.TextEditor:
                return await EditAsync(input, ct);
            case ToolNames.RunBuild:
                return Exec("dotnet", await sandbox.RunBuildAsync(new RunBuildRequest { Context = context(), Limits = Limits() }, ct));
            case ToolNames.RunFormat:
                return Exec("dotnet", await sandbox.RunFormatAsync(new RunFormatRequest { Context = context(), Limits = Limits() }, ct), workspaceChanged: true);
            case ToolNames.RunCommand:
            {
                var request = new RunCommandRequest { Context = context(), Limits = Limits() };
                request.Argv.Add(input.Strings("argv"));
                return Exec(request.Argv.FirstOrDefault(), await sandbox.RunCommandAsync(request, ct));
            }
            case ToolNames.RunTests:
            {
                RunTestsReply reply = await sandbox.RunTestsAsync(new RunTestsRequest { Context = context(), Filter = input.String("filter") ?? "", Limits = Limits() }, ct);
                var failing = reply.Failures.Select(f => f.Name).Order(StringComparer.Ordinal).ToList();
                var text = new StringBuilder($"total {reply.Total}, passed {reply.Passed}, failed {reply.Failed}, skipped {reply.Skipped}\n");
                foreach (TestCaseResult failure in reply.Failures) text.Append($"FAIL {failure.Name} ({failure.FailureKind}): {failure.Message}\n");
                return new ToolExecution(Cap(text.ToString()), reply.Exec?.ExitCode is not 0 && reply.Failed == 0, FailingTests: failing, Argv0: "dotnet", ExitCode: reply.Exec?.ExitCode);
            }
            default:
                return new ToolExecution($"{tool} is not a sandbox tool", true);
        }
    }

    private async Task<ToolExecution> EditAsync(ToolInput input, CancellationToken ct)
    {
        string path = input.String("path")!;
        var request = new EditRequest { Context = context(), Path = path, ExpectedFileSha256 = _knownSha.GetValueOrDefault(path, "") };
        switch (input.String("command"))
        {
            case "view":
                request.Command = EditCommand.View;
                if (input.Raw.TryGetValue("view_range", out var range) && range.GetArrayLength() == 2)
                {
                    request.ViewStartLine = range[0].GetInt32();
                    request.ViewEndLine = range[1].GetInt32();
                }
                break;
            case "create": request.Command = EditCommand.Create; request.FileText = input.String("file_text") ?? ""; break;
            case "str_replace": request.Command = EditCommand.StrReplace; request.OldStr = input.String("old_str") ?? ""; request.NewStr = input.String("new_str") ?? ""; break;
            case "insert": request.Command = EditCommand.Insert; request.InsertLine = input.Int("insert_line") ?? 0; request.NewStr = input.String("new_str") ?? ""; break;
        }
        EditReply reply = await sandbox.EditAsync(request, ct);
        if (reply.Stale) return new ToolExecution("the file changed since you last read it; view it again before editing", true);
        if (reply.FileSha256.Length > 0) _knownSha[path] = reply.FileSha256;
        bool changed = request.Command != EditCommand.View && !reply.Output.StartsWith("error", StringComparison.Ordinal);
        return new ToolExecution(Cap(reply.Output), reply.Output.StartsWith("error", StringComparison.Ordinal), WorkspaceChanged: changed);
    }

    private static ExecLimits Limits() => new() { TimeoutSeconds = (int)AgentCatalog.CommandTimeout.TotalSeconds, MaxOutputChars = AgentCatalog.ToolOutputMaxChars };

    private static ToolExecution Exec(string? argv0, ExecReply reply, bool workspaceChanged = false) =>
        new(Cap($"exit {reply.ExitCode}{(reply.TimedOut ? " (timed out)" : "")}\n{reply.Stdout}\n{reply.Stderr}"), reply.ExitCode != 0, workspaceChanged, Argv0: argv0, ExitCode: reply.ExitCode);

    private static ToolExecution Text(string output) => new(Cap(output), false);

    /// <summary>Caps tool output at 30,000 characters (spec Section 5.1).</summary>
    public static string Cap(string text) =>
        text.Length <= AgentCatalog.ToolOutputMaxChars ? text : text[..AgentCatalog.ToolOutputMaxChars] + "\n[output truncated]";
}
