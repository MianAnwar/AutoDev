using System.Security.Cryptography;
using System.Text;

namespace AutoDev.Policy.Activities;

/// <summary>Deterministic decision IDs: the same inputs under the same policy version give the same ID (spec Section 8.4).</summary>
internal static class PolicyDecisionIds
{
    public static string For(string policyVersion, string kind, params string?[] inputs) =>
        "pd_" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{policyVersion}|{kind}|{string.Join('|', inputs)}")))[..24];
}
