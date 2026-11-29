namespace AutoDev.Sandbox.Controller.Repos;

/// <summary>How <c>repo-fetcher</c> reaches a remote: the URL and the git environment (allowed protocol, proxy, credential).</summary>
public sealed record RepoRemoteAccess(string Url, IReadOnlyDictionary<string, string> Environment);
