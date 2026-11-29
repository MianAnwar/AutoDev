using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using AutoDev.Sandbox.Daemon.Git;
using AutoDev.Sandbox.Daemon.Services;
using AutoDev.Sandbox.Protocol;
using Microsoft.Extensions.Logging;

namespace AutoDev.Sandbox.Daemon.Workspace;

/// <summary>
/// <c>search_code(query, pathGlob)</c> (spec Section 5.3) over the tracked and untracked, non-ignored files that git
/// lists, so build output and <c>.git</c> are never searched. Every file passes <see cref="PathGuard"/>; symlinks,
/// special and binary files are skipped, and so are files on the PHI-fixture deny-list, by listed name or real path
/// (finding HYG-1; the count is logged as <c>sandbox.phi_fixture_denied</c>). The pattern is a .NET regular expression
/// with a per-match timeout, and the whole search has a time and output budget.
/// </summary>
public sealed class CodeSearch(WorkspaceGit git, PathGuard guard, ILogger<CodeSearch> logger)
{
    /// <summary>Default and maximum hits.</summary>
    public const int DefaultResults = 50, MaxResults = 200;

    private const int MaxLineChars = 300;
    private const int MaxFileBytes = 1024 * 1024;
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan SearchBudget = TimeSpan.FromSeconds(20);

    /// <summary>Runs the search.</summary>
    public async Task<SearchCodeReply> SearchAsync(SearchCodeRequest request, CancellationToken cancellationToken)
    {
        if (request.Query.Length is 0 or > 1000) throw RpcErrors.Invalid("query must be 1 to 1,000 characters");
        if (request.PathGlob.Length > 0 && !GlobMatcher.IsValidPattern(request.PathGlob)) throw RpcErrors.Invalid("Invalid path_glob");
        Regex pattern;
        try
        {
            pattern = new Regex(request.Query, RegexOptions.CultureInvariant, MatchTimeout);
        }
        catch (ArgumentException)
        {
            throw RpcErrors.Invalid("query is not a valid regular expression");
        }

        int limit = request.MaxResults <= 0 ? DefaultResults : Math.Min(request.MaxResults, MaxResults);
        var reply = new SearchCodeReply();
        int outputChars = 0;
        int skipped = 0;
        var clock = Stopwatch.StartNew();
        foreach (string path in (await git.ListFilesAsync(cancellationToken)).Order(StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (request.PathGlob.Length > 0 && !GlobMatcher.Matches(path, request.PathGlob)) continue;
            if (clock.Elapsed > SearchBudget) { reply.Truncated = true; break; }
            (string? text, bool denied) = ReadSearchable(path);
            if (denied) skipped++;
            if (text is null) continue;

            string[] lines = TextFile.Lines(text);
            for (int i = 0; i < lines.Length; i++)
            {
                bool hit;
                try
                {
                    hit = pattern.IsMatch(lines[i]);
                }
                catch (RegexMatchTimeoutException)
                {
                    throw RpcErrors.Invalid("query is too expensive; simplify the pattern");
                }
                if (!hit) continue;
                string line = lines[i].Length > MaxLineChars ? lines[i][..MaxLineChars] : lines[i];
                outputChars += path.Length + line.Length + 8;
                if (reply.Hits.Count == limit || outputChars > TextFile.MaxOutputChars)
                {
                    reply.Truncated = true;
                    return Done(reply, skipped);
                }
                reply.Hits.Add(new SearchHit { Path = path, Line = i + 1, Text = line });
            }
        }
        return Done(reply, skipped);
    }

    private SearchCodeReply Done(SearchCodeReply reply, int skipped)
    {
        if (skipped > 0) SandboxdLog.PhiFixtureDenied(logger, nameof(Sandboxd.SandboxdBase.SearchCode), "skipped", skipped);
        return reply;
    }

    // Denied is true when the file was skipped for the PHI-fixture deny-list (it is never read).
    private (string? Text, bool Denied) ReadSearchable(string path)
    {
        try
        {
            if (PathGuard.Normalize(path) != path) return (null, false);
            ReadDenyList denied = guard.DeniedReads;
            if (denied.Denies(path)) return (null, true);
            // ResolveForWrite does not follow a final symlink, so symlinked files are skipped rather than followed.
            ResolvedPath resolved = guard.ResolveForWrite(path);
            if (denied.Denies(resolved.RelativePath)) return (null, true);
            if (resolved.Type != EntryType.Regular || new FileInfo(resolved.FullPath).Length > MaxFileBytes) return (null, false);
            byte[] bytes = File.ReadAllBytes(resolved.FullPath);
            return (TextFile.LooksBinary(bytes) ? null : Encoding.UTF8.GetString(bytes), false);
        }
        catch (Grpc.Core.RpcException)
        {
            return (null, false); // outside the workspace, special or missing: not searchable
        }
    }
}
