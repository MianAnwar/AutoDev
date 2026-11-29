using System.Text;
using AutoDev.Sandbox.Protocol;

namespace AutoDev.Sandbox.Daemon.Workspace;

/// <summary>
/// The file tools: <c>read_file</c> (at most 400 lines), <c>list_dir</c>, <c>write_test_file</c> and
/// <c>str_replace_based_edit_tool</c> (view, create, str_replace, insert) with the stale-edit hash check (spec Section
/// 5.3). Every path goes through <see cref="PathGuard"/>; writes must match the bound writable globs on their resolved
/// real path. Paths on the PHI-fixture deny-list are neither read nor written, and <c>list_dir</c> leaves them out
/// (finding HYG-1). File content is never logged.
/// </summary>
public sealed class WorkspaceFiles(PathGuard guard)
{
    /// <summary>At most this many entries per <c>list_dir</c>.</summary>
    public const int MaxDirEntries = 1000;

    /// <summary><c>read_file(path, startLine, endLine)</c>.</summary>
    public ReadFileReply ReadFile(ReadFileRequest request)
    {
        (byte[] bytes, string[] lines) = ReadText(guard.ResolveForRead(request.Path));
        if (!TextFile.TryWindow(lines.Length, request.StartLine, request.EndLine, out int start, out int end))
            throw RpcErrors.Invalid("start_line is beyond the end of the file");
        string content = TextFile.Join(lines, start, end, out int last);
        return new ReadFileReply
        {
            Content = content,
            StartLine = start,
            EndLine = last,
            TotalLines = lines.Length,
            FileSha256 = TextFile.Sha256(bytes),
        };
    }

    /// <summary><c>list_dir(path)</c>: sorted entries, <c>.git</c> and PHI-fixture deny-list entries hidden, at most 1,000.</summary>
    public ListDirReply ListDir(ListDirRequest request)
    {
        ResolvedPath directory = ResolveDirectory(request.Path);
        ReadDenyList denied = guard.DeniedReads;
        string prefix = directory.RelativePath.Length == 0 ? "" : directory.RelativePath + "/";
        var reply = new ListDirReply();
        IEnumerable<FileSystemInfo> entries = new DirectoryInfo(directory.FullPath).EnumerateFileSystemInfos()
            .Where(e => !e.Name.Equals(".git", StringComparison.OrdinalIgnoreCase) && !denied.Denies(prefix + e.Name))
            .OrderBy(e => e.Name, StringComparer.Ordinal);
        foreach (FileSystemInfo entry in entries)
        {
            if (reply.Entries.Count == MaxDirEntries) { reply.Truncated = true; break; }
            EntryType type = FileTypeProbe.Probe(entry.FullName);
            reply.Entries.Add(new DirEntry
            {
                Name = entry.Name,
                IsDirectory = type == EntryType.Directory,
                Size = type == EntryType.Regular ? ((FileInfo)entry).Length : 0,
            });
        }
        return reply;
    }

    /// <summary>An existing directory inside the workspace (<c>list_dir</c>, the <c>run_command</c> working directory).</summary>
    public ResolvedPath ResolveDirectory(string path)
    {
        ResolvedPath directory = guard.ResolveForRead(path);
        return directory.Type == EntryType.Directory ? directory : throw RpcErrors.Invalid("Not a directory");
    }

    /// <summary><c>write_test_file(path, content)</c>: the resolved path must match a bound writable glob.</summary>
    public WriteFileReply WriteFile(WriteFileRequest request, IReadOnlyList<string> writableGlobs)
    {
        ResolvedPath target = ResolveWritable(request.Path, writableGlobs);
        byte[] bytes = Encoding.UTF8.GetBytes(request.Content);
        Write(target, bytes);
        return new WriteFileReply { FileSha256 = TextFile.Sha256(bytes) };
    }

    /// <summary>
    /// <c>str_replace_based_edit_tool</c>. A non-empty <c>expected_file_sha256</c> that does not match the current file
    /// returns <c>stale = true</c> and changes nothing.
    /// </summary>
    public EditReply Edit(EditRequest request, IReadOnlyList<string> writableGlobs)
    {
        if (request.Command == EditCommand.View) return View(request);
        ResolvedPath target = ResolveWritable(request.Path, writableGlobs);
        byte[]? current = target.Type == EntryType.Regular ? File.ReadAllBytes(target.FullPath) : null;
        string currentSha = current is null ? "" : TextFile.Sha256(current);
        if (request.ExpectedFileSha256.Length > 0 && !string.Equals(request.ExpectedFileSha256, currentSha, StringComparison.OrdinalIgnoreCase))
            return new EditReply { Stale = true, FileSha256 = currentSha, Output = "The file changed since it was last viewed; view it again before editing." };

        string updated;
        string output;
        switch (request.Command)
        {
            case EditCommand.Create:
                if (current is not null) throw RpcErrors.Invalid("The file already exists; use str_replace or insert");
                updated = request.FileText;
                output = $"Created {target.RelativePath}";
                break;
            case EditCommand.StrReplace:
                string text = Decode(current ?? throw RpcErrors.NotFound("No such file"));
                if (request.OldStr.Length == 0) throw RpcErrors.Invalid("old_str must not be empty");
                int index = text.IndexOf(request.OldStr, StringComparison.Ordinal);
                if (index < 0) throw RpcErrors.Invalid("old_str was not found in the file");
                if (text.IndexOf(request.OldStr, index + 1, StringComparison.Ordinal) >= 0)
                    throw RpcErrors.Invalid("old_str matches more than once; include more context to make it unique");
                updated = string.Concat(text.AsSpan(0, index), request.NewStr, text.AsSpan(index + request.OldStr.Length));
                output = $"Edited {target.RelativePath}\n" + Snippet(updated, LineOf(updated, index), request.NewStr);
                break;
            case EditCommand.Insert:
                string original = Decode(current ?? throw RpcErrors.NotFound("No such file"));
                updated = Insert(original, request.InsertLine, request.NewStr);
                output = $"Inserted into {target.RelativePath}\n" + Snippet(updated, request.InsertLine + 1, request.NewStr);
                break;
            default:
                throw RpcErrors.Invalid("Unknown edit command");
        }

        byte[] bytes = Encoding.UTF8.GetBytes(updated);
        Write(target, bytes);
        return new EditReply { Output = output, FileSha256 = TextFile.Sha256(bytes) };
    }

    private EditReply View(EditRequest request)
    {
        ResolvedPath path = guard.ResolveForRead(request.Path);
        if (path.Type == EntryType.Directory)
        {
            ListDirReply listing = ListDir(new ListDirRequest { Path = path.RelativePath });
            string names = string.Join('\n', listing.Entries.Select(e => e.IsDirectory ? e.Name + "/" : e.Name));
            return new EditReply { Output = names };
        }
        (byte[] bytes, string[] lines) = ReadText(path);
        if (!TextFile.TryWindow(lines.Length, request.ViewStartLine, request.ViewEndLine, out int start, out int end))
            throw RpcErrors.Invalid("view_start_line is beyond the end of the file");
        return new EditReply { Output = TextFile.Join(lines, start, end, out _, numbered: true), FileSha256 = TextFile.Sha256(bytes) };
    }

    private ResolvedPath ResolveWritable(string path, IReadOnlyList<string> writableGlobs)
    {
        ResolvedPath target = guard.ResolveForWrite(path);
        // str_replace and insert echo the surrounding lines, and a diff of a changed fixture would carry its old content.
        ReadDenyList denied = guard.DeniedReads;
        if (denied.Denies(PathGuard.Normalize(path)) || denied.Denies(target.RelativePath)) throw RpcErrors.PhiFixture();
        if (!GlobMatcher.MatchesAny(target.RelativePath, writableGlobs)) throw RpcErrors.Denied("The path is outside the writable scope");
        return target;
    }

    private void Write(ResolvedPath target, byte[] bytes)
    {
        if (bytes.Length > TextFile.MaxWriteBytes) throw RpcErrors.Invalid("Files over 256 KB are not allowed");
        guard.EnsureParentDirectories(target);
        File.WriteAllBytes(target.FullPath, bytes);
    }

    private static (byte[] Bytes, string[] Lines) ReadText(ResolvedPath path)
    {
        if (path.Type != EntryType.Regular) throw RpcErrors.Invalid("Not a regular file");
        if (new FileInfo(path.FullPath).Length > TextFile.MaxReadBytes) throw RpcErrors.Invalid("The file is too large to read");
        byte[] bytes = File.ReadAllBytes(path.FullPath);
        if (TextFile.LooksBinary(bytes)) throw RpcErrors.Invalid("Binary files cannot be read as text");
        return (bytes, TextFile.Lines(Decode(bytes)));
    }

    private static string Decode(byte[] bytes) => Encoding.UTF8.GetString(bytes);

    private static string Insert(string text, int afterLine, string newText)
    {
        string[] lines = TextFile.Lines(text);
        if (afterLine < 0 || afterLine > lines.Length) throw RpcErrors.Invalid("insert_line is outside the file");
        string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string block = newText.EndsWith('\n') ? newText : newText + newline;
        int offset = 0;
        for (int line = 0; line < afterLine; line++)
        {
            int next = text.IndexOf('\n', offset);
            offset = next < 0 ? text.Length : next + 1;
        }
        string prefix = text[..offset];
        if (offset == text.Length && text.Length > 0 && !text.EndsWith('\n')) prefix += newline;
        return prefix + block + text[offset..];
    }

    private static int LineOf(string text, int index) => text.AsSpan(0, index).Count('\n') + 1;

    private static string Snippet(string text, int firstLine, string inserted)
    {
        string[] lines = TextFile.Lines(text);
        int span = Math.Max(1, TextFile.Lines(inserted).Length);
        int start = Math.Max(1, firstLine - 4);
        int end = Math.Min(lines.Length, firstLine + span + 3);
        return end < start ? "" : TextFile.Join(lines, start, end, out _, numbered: true);
    }
}
