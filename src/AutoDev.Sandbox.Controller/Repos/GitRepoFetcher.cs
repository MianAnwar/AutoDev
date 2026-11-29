using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using AutoDev.Contracts;
using Microsoft.Extensions.Options;
using Temporalio.Exceptions;

namespace AutoDev.Sandbox.Controller.Repos;

/// <summary>
/// Builds bundles with git: fetch only the pinned commit with bounded history (<c>--shallow-since</c>, falling back to
/// depth 1 when the commit itself is older), point <c>refs/autodev/pin</c> at it and <c>git bundle create</c>. Builds for
/// the same (repo, SHA) are serialized; the result is immutable and cached.
/// </summary>
public sealed partial class GitRepoFetcher(GitProcess git, IRepoRemote remote, BundleCache cache, IOptions<SandboxOptions> options, TimeProvider time) : IRepoFetcher
{
    private const string PinRef = "refs/autodev/pin";
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _builds = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public async Task<string> ResolveBranchAsync(RepoId repo, string branch, CancellationToken cancellationToken)
    {
        if (!BranchPattern().IsMatch(branch) || branch.Contains("..", StringComparison.Ordinal))
            throw new ApplicationFailureException("Invalid base branch", errorType: ErrorTypes.BadRequest, nonRetryable: true);
        RepoRemoteAccess access = await remote.GetAsync(repo, cancellationToken);
        string output = await Classified(() => git.RunCheckedAsync(null, ["ls-remote", "--", access.Url, $"refs/heads/{branch}"], cancellationToken, access.Environment));
        string? sha = output.Split('\n').Select(line => line.Split('\t')).FirstOrDefault(parts => parts.Length == 2 && parts[1].Trim() == $"refs/heads/{branch}")?[0];
        return sha is not null ? BundleCache.RequireSha(sha) : throw new ApplicationFailureException("Base branch not found", errorType: ErrorTypes.GitHubNotFound, nonRetryable: true);
    }

    /// <inheritdoc />
    public async Task<RepoBundle> GetBundleAsync(RepoId repo, string sha, CancellationToken cancellationToken)
    {
        sha = BundleCache.RequireSha(sha);
        if (cache.TryGet(repo, sha) is { } cached) return cached;
        SemaphoreSlim gate = _builds.GetOrAdd($"{repo.FullName()}@{sha}", _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (cache.TryGet(repo, sha) is { } built) return built;
            RepoRemoteAccess access = await remote.GetAsync(repo, cancellationToken);
            string work = cache.TempPath(repo, ".git");
            try
            {
                await git.RunCheckedAsync(null, ["init", "--bare", "--quiet", work], cancellationToken);
                string since = (time.GetUtcNow() - TimeSpan.FromDays(options.Value.BundleHistoryDays)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                GitResult fetch = await git.RunAsync(work, ["fetch", "--quiet", "--no-tags", $"--shallow-since={since}", "--", access.Url, sha], access.Environment, cancellationToken);
                if (fetch.ExitCode != 0)
                    await Classified(() => git.RunCheckedAsync(work, ["fetch", "--quiet", "--no-tags", "--depth=1", "--", access.Url, sha], cancellationToken, access.Environment));
                await git.RunCheckedAsync(work, ["update-ref", PinRef, sha], cancellationToken);
                string bundle = cache.TempPath(repo, ".bundle");
                await git.RunCheckedAsync(work, ["bundle", "create", "--quiet", bundle, PinRef], cancellationToken);
                RepoBundle result = await cache.AddAsync(repo, sha, bundle, cancellationToken);
                MoveIntoPlace(work, cache.BareRepoPath(repo, sha));
                return result;
            }
            finally
            {
                if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<string> GetBareRepoAsync(RepoId repo, string sha, CancellationToken cancellationToken)
    {
        string bare = cache.BareRepoPath(repo, sha);
        if (Directory.Exists(bare)) return bare;
        RepoBundle bundle = await GetBundleAsync(repo, sha, cancellationToken);
        if (Directory.Exists(bare)) return bare;
        string work = cache.TempPath(repo, ".git");
        await git.RunCheckedAsync(null, ["clone", "--bare", "--quiet", "--", bundle.Path, work], cancellationToken);
        MoveIntoPlace(work, bare);
        return bare;
    }

    private static void MoveIntoPlace(string work, string target)
    {
        try
        {
            Directory.Move(work, target);
        }
        catch (IOException) when (Directory.Exists(target))
        {
            // Another build won the race; the content is identical.
        }
    }

    // Maps git transport failures to the spec's error types; RepoFetch options treat both as final (spec Section 10.6).
    private static async Task<string> Classified(Func<Task<string>> run)
    {
        try
        {
            return await run();
        }
        catch (GitCommandException e) when (AuthFailure().IsMatch(e.Stderr))
        {
            throw new ApplicationFailureException("Repository authentication failed", errorType: ErrorTypes.GitHubAuth);
        }
        catch (GitCommandException e) when (NotFound().IsMatch(e.Stderr))
        {
            throw new ApplicationFailureException("Repository or commit not found", errorType: ErrorTypes.GitHubNotFound);
        }
    }

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._/-]{0,199}$")]
    private static partial Regex BranchPattern();

    [GeneratedRegex("Authentication failed|could not read Username|HTTP 40[13]|returned error: 40[13]", RegexOptions.IgnoreCase)]
    private static partial Regex AuthFailure();

    [GeneratedRegex("not found|does not appear to be a git repository|couldn't find remote ref|not our ref|no such remote ref", RegexOptions.IgnoreCase)]
    private static partial Regex NotFound();
}
