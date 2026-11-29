using Grpc.Core;

namespace AutoDev.Sandbox.Tests.Support;

/// <summary>
/// A repository with synthetic PHI-shaped fixtures (no real data), and the refusal <c>sandboxd</c> returns for them
/// (spec Sections 5.3 and 9.1; finding HYG-1).
/// </summary>
public static class PhiFixtures
{
    /// <summary>The sample policy's <c>phiFixtureDenyList</c> (<c>config/autodev-policy/tool-policy.yaml</c>).</summary>
    public static readonly string[] PolicyDenyList = ["**/fixtures/phi/**", "**/TestData/Patients/**", "**/*.phi.json"];

    /// <summary>A token every fixture and one ordinary file contain.</summary>
    public const string Marker = "SYNTHETIC-PHI-MARKER";

    /// <summary>Fixtures under each deny-list pattern, a folder and a file symlink into them, and ordinary code.</summary>
    public static GitRepoFixture Repo(TempDirectory temp) => GitRepoFixture.Create(Path.Join(temp.Path, "origin"),
        new Dictionary<string, string>(GitRepoFixture.DefaultFiles)
        {
            ["tests/fixtures/phi/x.json"] = $"{{\"patient\":\"{Marker} one\"}}\n",
            ["tests/fixtures/readme.txt"] = "Fixtures for the parser tests.\n",
            ["tests/App.Tests/TestData/Patients/p1.json"] = $"{{\"patient\":\"{Marker} two\"}}\n",
            ["src/App/sample.phi.json"] = $"{{\"patient\":\"{Marker} three\"}}\n",
            ["src/App/Notes.md"] = $"The parser must handle {Marker} tokens.\n",
        },
        new Dictionary<string, string>
        {
            ["tests/data"] = "fixtures/phi",
            ["tests/patient.json"] = "fixtures/phi/x.json",
        });

    /// <summary>Asserts a PHI-fixture refusal: PERMISSION_DENIED whose message names the deny-list.</summary>
    public static async Task AssertDenied(Task call)
    {
        RpcException error = await Assert.ThrowsAsync<RpcException>(() => call);
        Assert.Equal(StatusCode.PermissionDenied, error.StatusCode);
        Assert.Contains("PHI-fixture deny-list", error.Status.Detail, StringComparison.Ordinal);
    }
}
