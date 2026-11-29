using AutoDev.GitHubApps.Directory;

namespace AutoDev.Activities.Tests.TestKit;

/// <summary>A fixed principal directory of the simulator's fictional people.</summary>
internal sealed class TestDirectory : IPrincipalDirectory
{
    public static readonly IReadOnlyList<PrincipalRecord> People =
    [
        new("oid-dokafor", "d.okafor@example.test", "dokafor", "U0OKAFOR", "acct-okafor"),
        new("oid-mchen", "m.chen@example.test", "mchen", "U0MCHEN", "acct-mchen"),
        new("oid-palvarez", "p.alvarez@example.test", "palvarez", "U0ALVAREZ", "acct-alvarez"),
    ];

    public Task<PrincipalRecord?> FindAsync(string entraOid, CancellationToken cancellationToken = default) =>
        Task.FromResult(People.FirstOrDefault(p => p.EntraOid == entraOid));

    public Task<PrincipalRecord?> FindByGitHubLoginAsync(string login, CancellationToken cancellationToken = default) =>
        Task.FromResult(People.FirstOrDefault(p => string.Equals(p.GitHubLogin, login, StringComparison.OrdinalIgnoreCase)));
}
