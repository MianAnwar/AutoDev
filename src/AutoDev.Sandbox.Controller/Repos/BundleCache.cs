using System.Security.Cryptography;
using System.Text.RegularExpressions;
using AutoDev.Contracts;
using Microsoft.Extensions.Options;

namespace AutoDev.Sandbox.Controller.Repos;

/// <summary>
/// The content-addressed bundle cache of <c>repo-fetcher</c>, keyed by repo and SHA (spec Section 3.1): the bundle, its
/// SHA-256 sidecar, a bare clone for repo maps and evidence checks, and the repo map per SHA. Entries are immutable;
/// writers build in a temp path and move into place.
/// </summary>
public sealed partial class BundleCache(IOptions<SandboxOptions> options)
{
    // TODO(spec §3.1): the cache is per replica (a persistent volume); a shared, blob-backed cache would avoid rebuilding
    // a bundle when PinRepo and AcquireSandbox land on different repo-fetcher replicas.

    /// <summary>The folder of one repo.</summary>
    public string Folder(RepoId repo)
    {
        if (!IsValidRepo(repo)) throw new ArgumentException("Invalid repository name", nameof(repo));
        string folder = Path.Join(options.Value.BundleCacheRoot, repo.Owner, repo.Name);
        Directory.CreateDirectory(folder);
        return folder;
    }

    /// <summary>The cached bundle, or null.</summary>
    public RepoBundle? TryGet(RepoId repo, string sha)
    {
        string bundle = BundlePath(repo, sha);
        string sidecar = bundle + ".sha256";
        if (!File.Exists(bundle) || !File.Exists(sidecar)) return null;
        return new RepoBundle(repo, sha, bundle, File.ReadAllText(sidecar).Trim(), new FileInfo(bundle).Length);
    }

    /// <summary>Moves a freshly built bundle into the cache and records its SHA-256.</summary>
    public async Task<RepoBundle> AddAsync(RepoId repo, string sha, string builtBundle, CancellationToken cancellationToken)
    {
        string sha256;
        await using (FileStream stream = File.OpenRead(builtBundle))
            sha256 = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken));
        string bundle = BundlePath(repo, sha);
        string sidecarTemp = builtBundle + ".sha256";
        await File.WriteAllTextAsync(sidecarTemp, sha256, cancellationToken);
        File.Move(builtBundle, bundle, overwrite: true);
        File.Move(sidecarTemp, bundle + ".sha256", overwrite: true);
        return new RepoBundle(repo, sha, bundle, sha256, new FileInfo(bundle).Length);
    }

    /// <summary>The bare clone of the bundle.</summary>
    public string BareRepoPath(RepoId repo, string sha) => Path.Join(Folder(repo), $"{RequireSha(sha)}.git");

    /// <summary>The cached <c>repo.map</c> body for the SHA.</summary>
    public string RepoMapPath(RepoId repo, string sha) => Path.Join(Folder(repo), $"{RequireSha(sha)}.repomap.json");

    /// <summary>A unique temp path inside the repo folder (same file system, so moves are atomic).</summary>
    public string TempPath(RepoId repo, string suffix) => Path.Join(Folder(repo), $"tmp-{Guid.NewGuid():N}{suffix}");

    private string BundlePath(RepoId repo, string sha) => Path.Join(Folder(repo), $"{RequireSha(sha)}.bundle");

    /// <summary>Throws unless <paramref name="sha"/> is a full lowercase or uppercase hex commit SHA.</summary>
    public static string RequireSha(string sha) => IsSha(sha) ? sha.ToLowerInvariant() : throw new ArgumentException("Expected a full commit SHA", nameof(sha));

    /// <summary>True for a full hex commit SHA (SHA-1 or SHA-256).</summary>
    public static bool IsSha(string sha) => ShaPattern().IsMatch(sha);

    /// <summary>True when the owner and name are safe folder names (GitHub's character set, never <c>.</c> or <c>..</c>).</summary>
    public static bool IsValidRepo(RepoId repo) =>
        NamePattern().IsMatch(repo.Owner) && NamePattern().IsMatch(repo.Name) && repo.Owner is not ("." or "..") && repo.Name is not ("." or "..");

    [GeneratedRegex("^[A-Za-z0-9._-]{1,100}$")]
    private static partial Regex NamePattern();

    [GeneratedRegex("^(?:[0-9a-fA-F]{40}|[0-9a-fA-F]{64})$")]
    private static partial Regex ShaPattern();
}
