using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using AutoDev.Contracts;

namespace AutoDev.Activities.GitHubWriter.Api;

/// <summary>
/// An in-memory GitHub for Local mode and tests (spec Section 11.6). Blob SHAs use git's object hashing; trees and
/// commits are content-addressed the same way, so identical content gives identical SHAs. Like the proxy, it offers no
/// force-push, ref delete or merge.
/// </summary>
public sealed class FakeGitHub : IGitHubWriteApi
{
    private readonly ConcurrentDictionary<string, byte[]> _blobs = new();
    private readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, (string Mode, string Blob)>> _trees = new();
    private readonly ConcurrentDictionary<string, GitCommitInfo> _commits = new();
    private readonly ConcurrentDictionary<string, string> _refs = new();
    private readonly ConcurrentDictionary<string, List<PullRequestInfo>> _pulls = new();
    private readonly ConcurrentDictionary<string, List<IssueCommentInfo>> _comments = new();
    private readonly ConcurrentDictionary<string, SortedSet<string>> _labels = new();
    private readonly Lock _gate = new();
    private long _nextId = 1000;

    /// <summary>
    /// Creates <paramref name="branch"/> in <paramref name="repo"/> with one commit holding <paramref name="files"/>; returns the
    /// commit SHA. <paramref name="commitSha"/> mirrors an existing upstream commit under its real SHA (for example the base a
    /// Local run pinned with git), so a publish can build on it.
    /// </summary>
    public string Seed(RepoId repo, string branch, IReadOnlyDictionary<string, string> files, string? commitSha = null)
    {
        var entries = files.ToDictionary(f => f.Key, f => ("100644", PutBlob(Encoding.UTF8.GetBytes(f.Value))), StringComparer.Ordinal);
        string tree = PutTree(entries);
        string commit = commitSha ?? PutCommit("seed", tree, []);
        if (commitSha is not null) _commits[commitSha] = new GitCommitInfo(commitSha, tree, []);
        _refs[RefKey(repo, branch)] = commit;
        return commit;
    }

    /// <summary>Comments on a PR, for assertions.</summary>
    public IReadOnlyList<IssueCommentInfo> CommentsOf(RepoId repo, int number) => _comments.TryGetValue(PrKey(repo, number), out var list) ? [.. list] : [];

    /// <summary>Labels on a PR, for assertions.</summary>
    public IReadOnlyCollection<string> LabelsOf(RepoId repo, int number) => _labels.TryGetValue(PrKey(repo, number), out var set) ? [.. set] : [];

    /// <inheritdoc />
    public Task<string?> GetBranchHeadAsync(RepoId repo, string branch, CancellationToken cancellationToken = default) =>
        Task.FromResult(_refs.TryGetValue(RefKey(repo, branch), out string? sha) ? sha : null);

    /// <inheritdoc />
    public Task<GitCommitInfo> GetCommitAsync(RepoId repo, string sha, CancellationToken cancellationToken = default) =>
        _commits.TryGetValue(sha, out GitCommitInfo? commit) ? Task.FromResult(commit) : throw new KeyNotFoundException("commit");

    /// <inheritdoc />
    public Task<byte[]?> GetFileAsync(RepoId repo, string path, string commitSha, CancellationToken cancellationToken = default)
    {
        GitCommitInfo commit = _commits[commitSha];
        return Task.FromResult(_trees[commit.TreeSha].TryGetValue(path, out var entry) ? _blobs[entry.Blob] : null);
    }

    /// <inheritdoc />
    public Task<string> CreateBlobAsync(RepoId repo, byte[] content, CancellationToken cancellationToken = default) => Task.FromResult(PutBlob(content));

    /// <inheritdoc />
    public Task<string> CreateTreeAsync(RepoId repo, string baseTreeSha, IReadOnlyList<TreeChange> changes, CancellationToken cancellationToken = default)
    {
        var entries = new Dictionary<string, (string Mode, string Blob)>(_trees[baseTreeSha], StringComparer.Ordinal);
        foreach (TreeChange change in changes)
        {
            if (change.BlobSha is null) entries.Remove(change.Path);
            else entries[change.Path] = (change.Mode, change.BlobSha);
        }
        return Task.FromResult(PutTree(entries));
    }

    /// <inheritdoc />
    public Task<string> CreateCommitAsync(RepoId repo, string message, string treeSha, string parentSha, CancellationToken cancellationToken = default) =>
        Task.FromResult(PutCommit(message, treeSha, [parentSha]));

    /// <inheritdoc />
    public Task<bool> TryCreateBranchAsync(RepoId repo, string branch, string sha, CancellationToken cancellationToken = default) =>
        Task.FromResult(_refs.TryAdd(RefKey(repo, branch), sha));

    /// <inheritdoc />
    public Task<bool> TryFastForwardBranchAsync(RepoId repo, string branch, string sha, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            string key = RefKey(repo, branch);
            if (!_refs.TryGetValue(key, out string? current) || !IsAncestor(current, sha)) return Task.FromResult(false);
            _refs[key] = sha;
            return Task.FromResult(true);
        }
    }

    /// <inheritdoc />
    public Task<PullRequestInfo?> FindOpenPullRequestAsync(RepoId target, string headOwner, string headBranch, CancellationToken cancellationToken = default)
    {
        lock (_gate)
            return Task.FromResult(Pulls(target).FirstOrDefault(p => p.State == "open" && p.HeadOwner == headOwner && p.HeadRef == headBranch));
    }

    /// <inheritdoc />
    public Task<PullRequestInfo?> TryCreateDraftPullRequestAsync(RepoId target, string title, string body, string headOwner, string headBranch,
        string baseBranch, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            List<PullRequestInfo> pulls = Pulls(target);
            if (pulls.Any(p => p.State == "open" && p.HeadOwner == headOwner && p.HeadRef == headBranch)) return Task.FromResult<PullRequestInfo?>(null);
            string headSha = _refs.GetValueOrDefault(RefKey(new RepoId(headOwner, target.Name), headBranch), "");
            string baseSha = _refs.GetValueOrDefault(RefKey(target, baseBranch), "");
            var pr = new PullRequestInfo(pulls.Count + 1, "open", false, true, headOwner, headBranch, headSha, baseSha, "autodev-writer[bot]", DateTimeOffset.UnixEpoch);
            pulls.Add(pr);
            return Task.FromResult<PullRequestInfo?>(pr);
        }
    }

    /// <inheritdoc />
    public Task<PullRequestInfo> GetPullRequestAsync(RepoId repo, int number, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            PullRequestInfo pr = Pulls(repo).Single(p => p.Number == number);
            return Task.FromResult(pr with { ETag = $"\"{Sha1($"{pr.State}|{pr.HeadSha}|{pr.Draft}")}\"" });
        }
    }

    /// <inheritdoc />
    public Task UpdatePullRequestAsync(RepoId repo, int number, string title, string body, CancellationToken cancellationToken = default) => Task.CompletedTask;

    /// <inheritdoc />
    public Task<bool> TryRequestReviewersAsync(RepoId repo, int number, IReadOnlyList<string> logins, IReadOnlyList<string> teamSlugs,
        CancellationToken cancellationToken = default) => Task.FromResult(logins.Count + teamSlugs.Count > 0);

    /// <inheritdoc />
    public Task<IReadOnlyList<IssueCommentInfo>> ListIssueCommentsAsync(RepoId repo, int number, CancellationToken cancellationToken = default) =>
        Task.FromResult(CommentsOf(repo, number));

    /// <inheritdoc />
    public Task<long> CreateIssueCommentAsync(RepoId repo, int number, string body, CancellationToken cancellationToken = default)
    {
        long id = Interlocked.Increment(ref _nextId);
        lock (_gate) _comments.GetOrAdd(PrKey(repo, number), _ => []).Add(new IssueCommentInfo(id, "autodev-writer[bot]", body, DateTimeOffset.UnixEpoch));
        return Task.FromResult(id);
    }

    /// <inheritdoc />
    public Task AddLabelsAsync(RepoId repo, int number, IReadOnlyList<string> labels, CancellationToken cancellationToken = default)
    {
        lock (_gate) _labels.GetOrAdd(PrKey(repo, number), _ => new SortedSet<string>(StringComparer.Ordinal)).UnionWith(labels);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<CiStatusInfo?> GetLatestCiAsync(RepoId repo, string sha, CancellationToken cancellationToken = default) => Task.FromResult<CiStatusInfo?>(null);

    private bool IsAncestor(string ancestor, string sha)
    {
        for (string? current = sha; current is not null; current = _commits.TryGetValue(current, out var c) ? c.Parents.FirstOrDefault() : null)
        {
            if (current == ancestor) return true;
        }
        return false;
    }

    private string PutBlob(byte[] content)
    {
        byte[] header = Encoding.ASCII.GetBytes($"blob {content.Length}\0");
        string sha = Convert.ToHexStringLower(SHA1.HashData([.. header, .. content]));
        _blobs.TryAdd(sha, content);
        return sha;
    }

    private string PutTree(IReadOnlyDictionary<string, (string Mode, string Blob)> entries)
    {
        string sha = Sha1(string.Join('\n', entries.OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => $"{e.Value.Mode} {e.Value.Blob} {e.Key}")));
        _trees.TryAdd(sha, entries);
        return sha;
    }

    private string PutCommit(string message, string tree, IReadOnlyList<string> parents)
    {
        string sha = Sha1($"tree {tree}\n{string.Join('\n', parents.Select(p => "parent " + p))}\n\n{message}");
        _commits.TryAdd(sha, new GitCommitInfo(sha, tree, parents));
        return sha;
    }

    private List<PullRequestInfo> Pulls(RepoId repo) => _pulls.GetOrAdd(repo.FullName().ToLowerInvariant(), _ => []);

    private static string RefKey(RepoId repo, string branch) => $"{repo.FullName().ToLowerInvariant()}:{branch}";

    private static string PrKey(RepoId repo, int number) => $"{repo.FullName().ToLowerInvariant()}#{number}";

    private static string Sha1(string text) => Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(text)));
}
