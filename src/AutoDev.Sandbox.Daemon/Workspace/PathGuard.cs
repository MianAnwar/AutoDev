namespace AutoDev.Sandbox.Daemon.Workspace;

/// <summary>A tool path resolved inside the workspace.</summary>
/// <param name="FullPath">The real absolute path (every symlink resolved).</param>
/// <param name="RelativePath">The real path relative to the workspace root, with <c>/</c> separators (empty for the root).</param>
public sealed record ResolvedPath(string FullPath, string RelativePath, EntryType Type);

/// <summary>
/// Confines every tool path to the workspace (spec Sections 3.2 Z4 and 9.1, sandbox escape). Paths must be relative,
/// without <c>..</c>, backslashes or control characters, and never touch <c>.git</c> (whose config and hooks would run
/// code in <c>sandboxd</c>'s own git calls). Resolution works like <c>realpath</c> confined to the root: every symlink
/// is followed hop by hop, and one that leaves the workspace or reaches <c>.git</c> is denied. FIFOs, sockets and devices
/// are never opened. Writable-glob checks run on the resolved real path, so <c>tests/link -> ../src</c> cannot widen
/// the Reproducer's overlay. The PHI-fixture deny-list bound at <c>Bind</c> (<see cref="DeniedReads"/>, finding HYG-1) is
/// judged on the requested name and on the resolved real path, so a symlink cannot lead into a denied folder.
/// </summary>
public sealed class PathGuard
{
    private const int MaxSymlinkHops = 40;

    private readonly Lock _gate = new();
    private ReadDenyList _deniedReads = ReadDenyList.Empty;

    /// <summary>Creates a guard for the workspace at <paramref name="root"/>.</summary>
    public PathGuard(string root) => Root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));

    /// <summary>The absolute workspace root.</summary>
    public string Root { get; }

    /// <summary>The PHI-fixture deny-list bound to this pod; empty until <c>Bind</c> sends one.</summary>
    public ReadDenyList DeniedReads
    {
        get { lock (_gate) return _deniedReads; }
    }

    /// <summary>Adds the deny-list patterns of a <c>Bind</c> (already validated); a re-bind never removes any.</summary>
    public void DenyReads(IEnumerable<string> patterns)
    {
        lock (_gate) _deniedReads = _deniedReads.With(patterns);
    }

    /// <summary>
    /// True when <paramref name="relative"/> (normalized), or the real path it resolves to inside the workspace, is on the
    /// deny-list. A path that does not resolve (an escape, or a historical path in a git argument) is judged by its name.
    /// </summary>
    public bool IsDenied(string relative)
    {
        ReadDenyList denied = DeniedReads;
        if (denied.IsEmpty) return false;
        if (denied.Denies(relative)) return true;
        try
        {
            return denied.Denies(Resolve(relative, followFinal: true).RelativePath);
        }
        catch (Grpc.Core.RpcException)
        {
            return false; // the callers' own checks refuse escapes and .git
        }
    }

    /// <summary>Throws the PHI-fixture refusal when <see cref="IsDenied"/>.</summary>
    public void RequireNotDenied(string relative)
    {
        if (IsDenied(relative)) throw RpcErrors.PhiFixture();
    }

    /// <summary>
    /// Validates a tool path and returns its normalized relative form (<c>""</c> for the root). Throws PERMISSION_DENIED
    /// for absolute paths, <c>..</c>, backslashes, control characters and <c>.git</c>.
    /// </summary>
    public static string Normalize(string? path)
    {
        if (string.IsNullOrEmpty(path) || path == ".") return "";
        if (path.Length > 4096) throw RpcErrors.Invalid("Path too long");
        if (path.Any(c => char.IsControl(c) || c == '\\')) throw RpcErrors.Denied("Path contains a control character or backslash");
        if (path[0] is '/' or '~' || (path.Length >= 2 && path[1] == ':')) throw RpcErrors.Denied("Absolute paths are not allowed");
        string[] segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries).Where(s => s != ".").ToArray();
        if (segments.Contains("..")) throw RpcErrors.Denied("Path traversal is not allowed");
        if (segments.Contains(".git", StringComparer.OrdinalIgnoreCase)) throw RpcErrors.Denied("The .git directory is not accessible");
        return string.Join('/', segments);
    }

    /// <summary>
    /// Resolves an existing regular file or directory for reading, following symlinks that stay inside. A path on the
    /// PHI-fixture deny-list, by name or by real path, is refused before its existence is revealed.
    /// </summary>
    public ResolvedPath ResolveForRead(string? path)
    {
        string relative = Normalize(path);
        ReadDenyList denied = DeniedReads;
        if (denied.Denies(relative)) throw RpcErrors.PhiFixture();
        ResolvedPath resolved = Resolve(relative, followFinal: true);
        if (denied.Denies(resolved.RelativePath)) throw RpcErrors.PhiFixture();
        return resolved.Type switch
        {
            EntryType.Missing => throw RpcErrors.NotFound("No such file or directory"),
            EntryType.Special => throw RpcErrors.Denied("Special files (devices, FIFOs, sockets) are not accessible"),
            _ => resolved,
        };
    }

    /// <summary>
    /// Resolves a path for writing. The parent chain may follow internal symlinks or not exist yet (the caller creates
    /// it); the final entry must be missing or a regular file, never a symlink, directory or special file.
    /// </summary>
    public ResolvedPath ResolveForWrite(string? path)
    {
        string relative = Normalize(path);
        if (relative.Length == 0) throw RpcErrors.Invalid("A file path is required");
        ResolvedPath resolved = Resolve(relative, followFinal: false);
        return resolved.Type switch
        {
            EntryType.Missing or EntryType.Regular => resolved,
            EntryType.Symlink => throw RpcErrors.Denied("Writing through a symlink is not allowed"),
            EntryType.Directory => throw RpcErrors.Invalid("The path is a directory"),
            _ => throw RpcErrors.Denied("Special files (devices, FIFOs, sockets) are not accessible"),
        };
    }

    /// <summary>Creates the missing parent directories of a write target, re-checking each one as it is created.</summary>
    public void EnsureParentDirectories(ResolvedPath target)
    {
        string[] segments = target.RelativePath.Split('/');
        string current = Root;
        for (int i = 0; i < segments.Length - 1; i++)
        {
            current = Path.Join(current, segments[i]);
            switch (FileTypeProbe.Probe(current))
            {
                case EntryType.Directory:
                    continue;
                case EntryType.Missing:
                    Directory.CreateDirectory(current);
                    continue;
                default:
                    throw RpcErrors.Denied("A parent of the path is not a directory");
            }
        }
    }

    private ResolvedPath Resolve(string relative, bool followFinal)
    {
        var pending = new LinkedList<string>(Split(relative));
        var real = new List<string>();
        EntryType type = EntryType.Directory;
        int hops = 0;
        while (pending.First is { } node)
        {
            string segment = node.Value;
            pending.RemoveFirst();
            if (segment is "" or ".") continue;
            if (segment == "..")
            {
                // Only symlink targets reach here (Normalize rejects ".." in tool paths); they may not climb above the root.
                if (real.Count == 0) throw RpcErrors.Denied("A symlink escapes the workspace");
                real.RemoveAt(real.Count - 1);
                type = EntryType.Directory;
                continue;
            }
            if (segment.Equals(".git", StringComparison.OrdinalIgnoreCase)) throw RpcErrors.Denied("The .git directory is not accessible");

            string candidate = Path.Join(Root, string.Join('/', real), segment);
            bool isLast = pending.Count == 0;
            type = FileTypeProbe.Probe(candidate);
            if (type == EntryType.Symlink && (followFinal || !isLast))
            {
                if (++hops > MaxSymlinkHops) throw RpcErrors.Denied("Too many symlinks");
                string target = new FileInfo(candidate).LinkTarget ?? throw RpcErrors.Denied("Unreadable symlink");
                if (Path.IsPathRooted(target))
                {
                    string full = Path.GetFullPath(target);
                    if (!IsUnderRoot(full)) throw RpcErrors.Denied("A symlink escapes the workspace");
                    real.Clear();
                    target = Path.GetRelativePath(Root, full);
                }
                foreach (string part in Split(target).Reverse()) pending.AddFirst(part);
                continue;
            }
            if (!isLast && type == EntryType.Missing)
            {
                // The rest does not exist yet: plain names under a real directory (a write creates them).
                real.Add(segment);
                real.AddRange(pending.Where(s => s is not ("" or ".")));
                if (real.Contains("..") || real.Contains(".git", StringComparer.OrdinalIgnoreCase)) throw RpcErrors.Denied("Invalid path");
                return Build(real, EntryType.Missing);
            }
            if (!isLast && type != EntryType.Directory) throw RpcErrors.NotFound("A parent of the path is not a directory");
            real.Add(segment);
        }
        return Build(real, type);
    }

    private ResolvedPath Build(List<string> real, EntryType type)
    {
        string relative = string.Join('/', real);
        return new ResolvedPath(relative.Length == 0 ? Root : Path.Join(Root, relative), relative, type);
    }

    private bool IsUnderRoot(string full) =>
        full == Root || full.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    private static string[] Split(string path) => path.Split('/', StringSplitOptions.RemoveEmptyEntries);
}
