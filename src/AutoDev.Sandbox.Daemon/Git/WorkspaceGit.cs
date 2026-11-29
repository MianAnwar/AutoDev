using System.Security.Cryptography;
using System.Text.RegularExpressions;
using AutoDev.Sandbox.Daemon.Execution;
using AutoDev.Sandbox.Daemon.Workspace;
using AutoDev.Sandbox.Protocol;
using Google.Protobuf;
using Microsoft.Extensions.Options;

namespace AutoDev.Sandbox.Daemon.Git;

/// <summary>
/// Git operations on the workspace (spec Sections 3.1 and 5.3): clone from the local bundle at the pinned SHA, the read
/// tools (<c>git_log</c>, <c>git_blame</c>, <c>git_show</c>, <c>git_diff</c>), workspace patches for checkpoints,
/// <c>ApplyPatch</c>, and <c>impl.changeset</c> extraction with per-file facts. Nothing is ever committed: patches and
/// changesets are diffs of a throwaway index (base SHA plus the working tree) against the base, so the real index and
/// the agent's view of <c>git status</c> are untouched. Build outputs (<c>bin</c>, <c>obj</c>, <c>TestResults</c>) never
/// enter a patch. The read tools refuse a path on the PHI-fixture deny-list (by name or real path), and <c>git_show</c>
/// and <c>git_diff</c> exclude every denied path from their output (finding HYG-1).
/// </summary>
public sealed partial class WorkspaceGit(GitCli git, PathGuard guard, IOptions<SandboxdOptions> options)
{
    /// <summary>At most this many commits per <c>git_log</c>.</summary>
    public const int MaxLogCount = 100;

    /// <summary>Pathspecs that keep build output out of every snapshot.</summary>
    public static readonly IReadOnlyList<string> BuildOutputExcludes =
        [":(exclude,glob)**/bin/**", ":(exclude,glob)**/obj/**", ":(exclude,glob)**/TestResults/**"];

    private static readonly string[] HardenedDiff = ["--no-ext-diff", "--no-textconv", "--no-color"];

    private readonly SandboxdOptions _options = options.Value;
    private readonly Lock _gate = new();
    private string? _headSha;

    /// <summary>The checked-out base SHA, or null before <c>Materialize</c>.</summary>
    public string? HeadSha
    {
        get { lock (_gate) return _headSha; }
    }

    private string Root => guard.Root;

    /// <summary>
    /// <c>Materialize(bundleRef, sha256)</c>: verifies the bundle the controller streamed into the inbox, clones it with
    /// the file transport only, and checks out the pinned SHA detached. Idempotent for the same SHA.
    /// </summary>
    public async Task<MaterializeReply> MaterializeAsync(MaterializeRequest request, CancellationToken cancellationToken)
    {
        if (!BundleRefPattern().IsMatch(request.BundleRef)) throw RpcErrors.Invalid("Invalid bundle_ref");
        if (!ShaPattern().IsMatch(request.BaseSha)) throw RpcErrors.Invalid("base_sha must be a full commit SHA");
        if (HeadSha is { } head)
        {
            if (string.Equals(head, request.BaseSha, StringComparison.OrdinalIgnoreCase)) return new MaterializeReply { HeadSha = head, Files = await CountFilesAsync(cancellationToken) };
            throw RpcErrors.Precondition("The workspace is already materialized at another SHA");
        }

        string bundle = Path.Join(_options.InboxRoot, request.BundleRef);
        if (FileTypeProbe.Probe(bundle) != EntryType.Regular) throw RpcErrors.NotFound("The bundle has not been streamed into the sandbox");
        await using (FileStream stream = File.OpenRead(bundle))
        {
            string actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken));
            if (!string.Equals(actual, request.BundleSha256, StringComparison.OrdinalIgnoreCase)) throw RpcErrors.Invalid("bundle_sha256 does not match the bundle");
        }
        Directory.CreateDirectory(Root);
        if (Directory.EnumerateFileSystemEntries(Root).Any()) throw RpcErrors.Precondition("The workspace is not empty");

        await git.RunCheckedAsync(_options.ScratchRoot, ["clone", "--no-checkout", "--quiet", "--", bundle, Root], cancellationToken);
        ExecResult checkout = await git.RunAsync(Root, ["checkout", "--quiet", "--detach", request.BaseSha], cancellationToken);
        if (checkout.ExitCode != 0) throw RpcErrors.NotFound("base_sha is not in the bundle");
        await git.RunCheckedAsync(Root, ["remote", "remove", "origin"], cancellationToken);
        string resolved = (await git.RunCheckedAsync(Root, ["rev-parse", "HEAD"], cancellationToken)).Trim();
        if (!string.Equals(resolved, request.BaseSha, StringComparison.OrdinalIgnoreCase)) throw RpcErrors.Internal("HEAD does not match base_sha");
        lock (_gate) _headSha = resolved;
        return new MaterializeReply { HeadSha = resolved, Files = await CountFilesAsync(cancellationToken) };
    }

    /// <summary><c>CaptureWorkspacePatch</c>: the binary diff of the writable globs against the base (for <c>agent.checkpoint</c>).</summary>
    public async Task<PatchReply> CapturePatchAsync(IReadOnlyList<string> writableGlobs, CancellationToken cancellationToken)
    {
        byte[] patch = await DiffBytesAsync(writableGlobs, cancellationToken);
        return new PatchReply { Patch = ByteString.CopyFrom(patch), PatchSha256 = TextFile.Sha256(patch) };
    }

    /// <summary><c>ExtractChangeset</c>: the hardened diff plus the per-file facts <c>ValidateChangeset</c> re-checks.</summary>
    public async Task<ChangesetReply> ExtractChangesetAsync(IReadOnlyList<string> writableGlobs, CancellationToken cancellationToken)
    {
        RequireMaterialized();
        string[] pathspecs = Pathspecs(writableGlobs);
        var reply = new ChangesetReply();
        if (pathspecs.Length == 0)
        {
            reply.DiffSha256 = TextFile.Sha256([]);
            return reply;
        }
        await WithSnapshotIndexAsync(async index =>
        {
            byte[] diff = await git.RunBinaryCheckedAsync(Root, ["diff", "--cached", "--binary", "--full-index", "-M", .. HardenedDiff, "HEAD", "--", .. pathspecs], cancellationToken, index);
            string raw = await git.RunCheckedAsync(Root, ["diff", "--cached", "--raw", "-z", "--no-abbrev", "-M", .. HardenedDiff, "HEAD", "--", .. pathspecs], cancellationToken, index);
            string numstat = await git.RunCheckedAsync(Root, ["diff", "--cached", "--numstat", "-z", "-M", .. HardenedDiff, "HEAD", "--", .. pathspecs], cancellationToken, index);
            IReadOnlyDictionary<string, (int, int, bool)> stats = ChangesetFacts.ParseNumstat(numstat);
            foreach (RawEntry entry in ChangesetFacts.ParseRaw(raw))
            {
                (long size, string? head) = entry.Status == 'D' || entry.NewMode == ChangesetFacts.GitlinkMode
                    ? (0L, null)
                    : await BlobFactsAsync(entry.NewBlob, cancellationToken);
                reply.Files.Add(ChangesetFacts.ToChangedFile(entry, stats.GetValueOrDefault(entry.Path), size, head));
            }
            reply.Diff = ByteString.CopyFrom(diff);
            reply.DiffSha256 = TextFile.Sha256(diff);
            return 0;
        }, cancellationToken);
        return reply;
    }

    /// <summary>
    /// <c>ApplyPatch</c>: verifies the SHA-256, checks the whole patch first and applies nothing when any hunk conflicts.
    /// </summary>
    public async Task<ApplyPatchReply> ApplyPatchAsync(ApplyPatchRequest request, CancellationToken cancellationToken)
    {
        RequireMaterialized();
        byte[] patch = request.Patch.ToByteArray();
        if (!string.Equals(TextFile.Sha256(patch), request.PatchSha256, StringComparison.OrdinalIgnoreCase)) throw RpcErrors.Invalid("patch_sha256 does not match the patch");
        if (patch.Length == 0) return new ApplyPatchReply { Applied = true };

        string file = Path.Join(_options.ScratchRoot, $"patch-{Guid.NewGuid():N}.diff");
        await File.WriteAllBytesAsync(file, patch, cancellationToken);
        try
        {
            ExecResult check = await git.RunAsync(Root, ["apply", "--check", "--binary", "--whitespace=nowarn", file], cancellationToken);
            if (check.ExitCode != 0)
            {
                var conflicted = new ApplyPatchReply { Applied = false };
                conflicted.ConflictingPaths.AddRange(ConflictingPaths(check.Stderr));
                return conflicted;
            }
            await git.RunCheckedAsync(Root, ["apply", "--binary", "--whitespace=nowarn", file], cancellationToken);
            return new ApplyPatchReply { Applied = true };
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary><c>git_log(path, n)</c>: commit metadata only (no patches).</summary>
    public async Task<TextReply> LogAsync(string path, int maxCount, CancellationToken cancellationToken)
    {
        string relative = PathGuard.Normalize(path);
        guard.RequireNotDenied(relative);
        int count = maxCount <= 0 ? 20 : Math.Min(maxCount, MaxLogCount);
        List<string> arguments = ["log", "--no-color", "--date=short", "--format=%h %ad %an%n    %s", $"--max-count={count}"];
        if (relative.Length > 0) arguments.AddRange(["--", relative]);
        return ToText(await git.RunAsync(RequireMaterialized(), arguments, cancellationToken));
    }

    /// <summary><c>git_blame(path, startLine, endLine)</c>, at most 400 lines.</summary>
    public async Task<TextReply> BlameAsync(string path, int startLine, int endLine, CancellationToken cancellationToken)
    {
        ResolvedPath file = guard.ResolveForRead(path);
        if (file.Type != EntryType.Regular) throw RpcErrors.Invalid("Not a regular file");
        int total = TextFile.Lines(await File.ReadAllTextAsync(file.FullPath, cancellationToken)).Length;
        if (!TextFile.TryWindow(total, startLine, endLine, out int start, out int end) || total == 0) throw RpcErrors.Invalid("The line range is outside the file");
        return ToText(await git.RunAsync(RequireMaterialized(), ["blame", "-L", $"{start},{end}", "--", file.RelativePath], cancellationToken));
    }

    /// <summary><c>git_show(sha, path)</c>: the commit, limited to <paramref name="path"/> when given, without denied paths.</summary>
    public async Task<TextReply> ShowAsync(string sha, string path, CancellationToken cancellationToken)
    {
        if (!RevisionPattern().IsMatch(sha)) throw RpcErrors.Invalid("sha must be a hexadecimal commit ID");
        string relative = PathGuard.Normalize(path);
        guard.RequireNotDenied(relative);
        List<string> pathspecs = [.. relative.Length > 0 ? [relative] : Array.Empty<string>(), .. guard.DeniedReads.GitExcludes()];
        List<string> arguments = ["show", "--stat", "--patch", .. HardenedDiff, sha];
        if (pathspecs.Count > 0) arguments.AddRange(["--", .. pathspecs]);
        ExecResult result = await git.RunAsync(RequireMaterialized(), arguments, cancellationToken);
        if (result.ExitCode != 0) throw RpcErrors.NotFound("Unknown revision");
        return ToText(result);
    }

    /// <summary><c>git_diff(paths)</c>: working tree (including new files) against the base, without denied paths.</summary>
    public async Task<TextReply> DiffAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        RequireMaterialized();
        string[] relative = paths.Select(PathGuard.Normalize).Where(p => p.Length > 0).ToArray();
        foreach (string path in relative) guard.RequireNotDenied(path);
        string[] pathspecs = relative.Length == 0 ? ["."] : relative;
        return await WithSnapshotIndexAsync(async index =>
            ToText(await git.RunAsync(Root, ["diff", "--cached", "-M", .. HardenedDiff, "HEAD", "--", .. pathspecs, .. BuildOutputExcludes, .. guard.DeniedReads.GitExcludes()],
                cancellationToken, index)),
            cancellationToken);
    }

    /// <summary>Tracked and untracked, non-ignored files (the search corpus).</summary>
    public async Task<IReadOnlyList<string>> ListFilesAsync(CancellationToken cancellationToken)
    {
        string output = await git.RunCheckedAsync(RequireMaterialized(), ["ls-files", "-z", "--cached", "--others", "--exclude-standard"], cancellationToken);
        return output.Split('\0', StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Verification: every changed path that matches <paramref name="infrastructureGlobs"/> is restored to the base SHA
    /// (added ones are removed); the list of such paths is returned, and a non-empty list fails verification. An entry
    /// <c>!path</c> names one exact path that keeps the changeset's version and is not reported: the controller sends it
    /// only for a planned <c>PackageVersion</c> edit it has validated (spec Sections 5.3 and 9.1).
    /// </summary>
    public async Task<IReadOnlyList<string>> RestoreBuildInfrastructureAsync(IReadOnlyList<string> infrastructureGlobs, CancellationToken cancellationToken)
    {
        RequireMaterialized();
        HashSet<string> kept = infrastructureGlobs.Where(IsKeptPath).Select(g => g[1..]).ToHashSet(StringComparer.Ordinal);
        List<string> globs = infrastructureGlobs.Where(g => !g.StartsWith('!')).ToList();
        string nameStatus = await WithSnapshotIndexAsync(index =>
            git.RunCheckedAsync(Root, ["diff", "--cached", "--name-status", "-z", "--no-renames", .. HardenedDiff, "HEAD", "--", ".", .. BuildOutputExcludes], cancellationToken, index),
            cancellationToken);
        string[] fields = nameStatus.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        var differences = new List<string>();
        for (int i = 0; i + 1 < fields.Length; i += 2)
        {
            (string status, string path) = (fields[i], fields[i + 1]);
            if (!GlobMatcher.MatchesAny(path, globs) || kept.Contains(path)) continue;
            differences.Add(path);
            if (status == "A") File.Delete(Path.Join(Root, path));
            else await git.RunCheckedAsync(Root, ["checkout", "--quiet", "HEAD", "--", path], cancellationToken);
        }
        differences.Sort(StringComparer.Ordinal);
        return differences;
    }

    /// <summary>True for a <c>!path</c> entry of the build-infrastructure list: <c>!</c> plus a valid pattern with no wildcard.</summary>
    public static bool IsKeptPath(string entry) =>
        entry.Length > 1 && entry[0] == '!' && entry.IndexOfAny(['*', '?']) < 0 && GlobMatcher.IsValidPattern(entry[1..]);

    /// <summary>The <c>:(glob)</c> pathspecs of the writable globs plus the build-output excludes; empty when nothing is writable.</summary>
    public static string[] Pathspecs(IReadOnlyList<string> writableGlobs) =>
        writableGlobs.Count == 0
            ? []
            : [.. writableGlobs.Select(g => ":(glob)" + (g.Contains('/') ? g : "**/" + g)), .. BuildOutputExcludes];

    private async Task<byte[]> DiffBytesAsync(IReadOnlyList<string> writableGlobs, CancellationToken cancellationToken)
    {
        RequireMaterialized();
        string[] pathspecs = Pathspecs(writableGlobs);
        if (pathspecs.Length == 0) return [];
        return await WithSnapshotIndexAsync(index =>
            git.RunBinaryCheckedAsync(Root, ["diff", "--cached", "--binary", "--full-index", "-M", .. HardenedDiff, "HEAD", "--", .. pathspecs], cancellationToken, index),
            cancellationToken);
    }

    // A throwaway index = HEAD plus the working tree (new, changed and deleted files), so diffs see untracked files.
    private async Task<T> WithSnapshotIndexAsync<T>(Func<string, Task<T>> body, CancellationToken cancellationToken)
    {
        string index = Path.Join(_options.ScratchRoot, $"index-{Guid.NewGuid():N}");
        try
        {
            await git.RunCheckedAsync(Root, ["read-tree", "HEAD"], cancellationToken, index);
            await git.RunCheckedAsync(Root, ["add", "-A", "--", ".", .. BuildOutputExcludes], cancellationToken, index);
            return await body(index);
        }
        finally
        {
            File.Delete(index);
        }
    }

    private async Task<(long Size, string? Head)> BlobFactsAsync(string blob, CancellationToken cancellationToken)
    {
        long size = long.Parse((await git.RunCheckedAsync(Root, ["cat-file", "-s", blob], cancellationToken)).Trim(), System.Globalization.CultureInfo.InvariantCulture);
        if (size > 1024) return (size, null);
        string head = await git.RunCheckedAsync(Root, ["cat-file", "blob", blob], cancellationToken);
        return (size, head);
    }

    private async Task<long> CountFilesAsync(CancellationToken cancellationToken) =>
        (await git.RunCheckedAsync(Root, ["ls-files", "-z"], cancellationToken)).Split('\0', StringSplitOptions.RemoveEmptyEntries).LongLength;

    private string RequireMaterialized() => HeadSha is null ? throw RpcErrors.Precondition("The workspace is not materialized") : Root;

    private static TextReply ToText(ExecResult result)
    {
        string text = result.Stdout.Length > 0 || result.ExitCode == 0 ? result.Stdout : result.Stderr;
        bool truncated = result.Truncated || text.Length > ExecLimitsPolicy.MaxOutputChars;
        return new TextReply { Text = truncated && text.Length > ExecLimitsPolicy.MaxOutputChars ? text[..ExecLimitsPolicy.MaxOutputChars] : text, Truncated = truncated };
    }

    private static IEnumerable<string> ConflictingPaths(string stderr)
    {
        var paths = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string line in stderr.Split('\n'))
        {
            Match match = ConflictPattern().Match(line.TrimEnd('\r'));
            if (match.Success) paths.Add(match.Groups["path"].Value);
        }
        return paths;
    }

    [GeneratedRegex("^[A-Za-z0-9._-]{1,200}$")]
    private static partial Regex BundleRefPattern();

    [GeneratedRegex("^(?:[0-9a-fA-F]{40}|[0-9a-fA-F]{64})$")]
    private static partial Regex ShaPattern();

    [GeneratedRegex("^[0-9a-fA-F]{4,64}$")]
    private static partial Regex RevisionPattern();

    [GeneratedRegex("^error: (?:patch failed: (?<path>.+):\\d+|(?<path>.+?): (?:patch does not apply|already exists in working directory|does not exist in index|No such file or directory|does not match index|already exists in index))$")]
    private static partial Regex ConflictPattern();
}
