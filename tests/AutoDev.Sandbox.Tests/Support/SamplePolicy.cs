using AutoDev.Policy;
using AutoDev.Policy.Rules;
using Microsoft.Extensions.Options;

namespace AutoDev.Sandbox.Tests.Support;

/// <summary>The sample <c>autodev-policy</c> release in the repository (<c>config/autodev-policy</c>), and policy stubs.</summary>
public static class SamplePolicy
{
    /// <summary>The absolute path of <c>config/autodev-policy</c>, found above the test binaries.</summary>
    public static string Directory { get; } = Find();

    /// <summary>The sample release, loaded through AutoDev.Policy as the hosts load it.</summary>
    public static IPolicySource Source { get; } = new FilePolicySource(Options.Create(new PolicyOptions { PolicyPath = Directory }));

    /// <summary>A policy whose only content is the PHI-fixture deny-list <paramref name="denied"/>.</summary>
    public static IPolicySource WithDenyList(params string[] denied) => new Stub(new PolicyBundle("test", new RoutingPolicy(), new AutonomyPolicy(),
        new ApprovalPolicy(), new ToolPolicy { PhiFixtureDenyList = [.. denied] }, new BudgetPolicy(), new Dictionary<string, RiskMap>()));

    private static string Find()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Join(dir.FullName, "config", "autodev-policy");
            if (System.IO.Directory.Exists(candidate)) return candidate;
        }
        throw new DirectoryNotFoundException("config/autodev-policy not found above the test directory");
    }

    private sealed class Stub(PolicyBundle bundle) : IPolicySource
    {
        public PolicyBundle Current => bundle;
    }
}
