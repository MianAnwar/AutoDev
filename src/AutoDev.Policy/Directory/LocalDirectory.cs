using AutoDev.Contracts.Model;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace AutoDev.Policy.Directory;

/// <summary>
/// The Local-mode fake for CODEOWNERS and the role directory, seeded from YAML or in code (tests). It is never
/// registered in Production.
/// </summary>
public sealed class LocalDirectory : ICodeOwnersSource, IRoleDirectory
{
    /// <summary>CODEOWNERS text per repo (<c>owner/name</c>).</summary>
    public Dictionary<string, string> CodeOwners { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Object IDs behind each handle (for example <c>@tk-owners</c>).</summary>
    public Dictionary<string, List<string>> Handles { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Group members by group name.</summary>
    public Dictionary<string, List<string>> Groups { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Team role holders: team, then role, then object IDs.</summary>
    public Dictionary<string, Dictionary<ActorRole, List<string>>> Teams { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Loads a directory YAML file.</summary>
    public static LocalDirectory Load(string path) =>
        new DeserializerBuilder().WithNamingConvention(CamelCaseNamingConvention.Instance).Build()
            .Deserialize<LocalDirectory>(File.ReadAllText(path)) ?? new LocalDirectory();

    /// <inheritdoc />
    public Task<CodeOwnersFile> GetAsync(Contracts.RepoId repo, string? baseSha, CancellationToken cancellationToken) =>
        Task.FromResult(CodeOwners.TryGetValue(repo.FullName(), out string? text) ? CodeOwnersFile.Parse(text) : CodeOwnersFile.Empty);

    /// <inheritdoc />
    public Task<IReadOnlySet<string>> GetGroupMembersAsync(string group, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlySet<string>>(Groups.TryGetValue(group, out List<string>? members) ? members.ToHashSet(StringComparer.Ordinal) : []);

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<string, IReadOnlyList<ActorRole>>> GetTeamRolesAsync(string team, CancellationToken cancellationToken)
    {
        var byOid = new Dictionary<string, IReadOnlyList<ActorRole>>(StringComparer.Ordinal);
        if (Teams.TryGetValue(team, out Dictionary<ActorRole, List<string>>? roles))
            foreach (var group in roles.SelectMany(r => r.Value.Select(oid => (oid, r.Key))).GroupBy(x => x.oid))
                byOid[group.Key] = group.Select(x => x.Key).Distinct().ToList();
        return Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<ActorRole>>>(byOid);
    }

    /// <inheritdoc />
    public Task<IReadOnlySet<string>> ResolveHandlesAsync(IReadOnlyList<string> handles, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlySet<string>>(handles.SelectMany(h => Handles.TryGetValue(h, out List<string>? oids) ? oids : []).ToHashSet(StringComparer.Ordinal));
}
