using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AutoDev.Policy.Rules;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace AutoDev.Policy;

/// <summary>
/// Loads an <c>autodev-policy</c> directory: <c>release.yaml</c>, <c>routing.yaml</c>, <c>autonomy.yaml</c>,
/// <c>approvals.yaml</c>, <c>tool-policy.yaml</c>, <c>budgets.yaml</c> and <c>risk-maps/{owner}/{name}.yaml</c>
/// (spec Sections 8.3, 8.4 and 8.10). Unknown keys fail the load, so a typo can never silently relax a rule.
/// </summary>
public static partial class PolicyLoader
{
    private static readonly IDeserializer Yaml = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .Build();

    /// <summary>Loads and validates the policy in <paramref name="directory"/>.</summary>
    // TODO(spec §8.10): verify the signed release (signature over the file hashes) before loading in Production.
    public static PolicyBundle LoadDirectory(string directory)
    {
        if (!System.IO.Directory.Exists(directory)) throw new DirectoryNotFoundException($"Policy directory not found: {directory}");
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (string path in System.IO.Directory.EnumerateFiles(directory, "*.yaml", SearchOption.AllDirectories))
            files[Path.GetRelativePath(directory, path).Replace('\\', '/')] = File.ReadAllText(path);
        return Load(files);
    }

    /// <summary>Loads a policy from relative file names and their YAML text.</summary>
    public static PolicyBundle Load(IReadOnlyDictionary<string, string> files)
    {
        ReleaseInfo release = Read<ReleaseInfo>(files, "release.yaml");
        if (string.IsNullOrWhiteSpace(release.Version)) throw new InvalidDataException("release.yaml: version is required");

        var riskMaps = new Dictionary<string, RiskMap>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, text) in files.Where(f => f.Key.StartsWith("risk-maps/", StringComparison.Ordinal)))
        {
            RiskMap map = Yaml.Deserialize<RiskMap>(text) ?? throw new InvalidDataException($"{name} is empty");
            if (string.IsNullOrWhiteSpace(map.Repo)) throw new InvalidDataException($"{name}: repo is required");
            riskMaps[map.Repo] = map;
        }

        var bundle = new PolicyBundle(
            $"{release.Version}+{ContentHash(files)}",
            Read<RoutingPolicy>(files, "routing.yaml"),
            Read<AutonomyPolicy>(files, "autonomy.yaml"),
            Read<ApprovalPolicy>(files, "approvals.yaml"),
            Read<ToolPolicy>(files, "tool-policy.yaml"),
            Read<BudgetPolicy>(files, "budgets.yaml"),
            riskMaps);
        Validate(bundle);
        return bundle;
    }

    private static T Read<T>(IReadOnlyDictionary<string, string> files, string name) where T : new() =>
        files.TryGetValue(name, out string? text)
            ? Yaml.Deserialize<T>(text) ?? throw new InvalidDataException($"{name} is empty")
            : throw new InvalidDataException($"Policy file {name} is missing");

    private static void Validate(PolicyBundle bundle)
    {
        foreach (string tier in new[] { "Low", "Medium", "MediumFeature", "High", "HighFeature" })
        {
            if (!bundle.Approvals.Tiers.TryGetValue(tier, out TierApproval? rule)) throw new InvalidDataException($"approvals.yaml: tier {tier} is missing");
            if (rule.RoleSlots.Count != rule.Quorum) throw new InvalidDataException($"approvals.yaml: {tier} quorum must equal its role slots");
        }
        if (string.IsNullOrWhiteSpace(bundle.Approvals.StepUpAuthContext)) throw new InvalidDataException("approvals.yaml: stepUpAuthContext must not be blank");
        if (bundle.Tools.ProtectedPaths.Count == 0) throw new InvalidDataException("tool-policy.yaml: protectedPaths must not be empty");
        foreach (var repo in bundle.Routing.Repos.Where(r => r.Allowlisted && bundle.FindRiskMap(r.Repo) is null))
            throw new InvalidDataException($"Allowlisted repo {repo.Repo} has no risk map");
        foreach (RepoRule repo in bundle.Routing.Repos.Where(r => r.Allowlisted))
        {
            // Section 8.6: the fork lives in a separate bot organization, never in the target repo's own.
            string? forkOwner = bundle.ForkOwnerOf(repo);
            if (forkOwner is not null && (!GitHubOwner().IsMatch(forkOwner) ||
                    string.Equals(forkOwner, repo.Repo.Split('/')[0], StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException($"routing.yaml: {repo.Repo} needs a fork owner that is a GitHub organization other than its own");
        }
    }

    [GeneratedRegex("^[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})$", RegexOptions.CultureInvariant)]
    private static partial Regex GitHubOwner();

    private static string ContentHash(IReadOnlyDictionary<string, string> files)
    {
        var all = new StringBuilder();
        foreach (var (name, text) in files.OrderBy(f => f.Key, StringComparer.Ordinal)) all.Append(name).Append('\n').Append(text).Append('\n');
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(all.ToString())))[..12];
    }
}
