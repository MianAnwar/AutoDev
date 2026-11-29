using System.Runtime.CompilerServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AutoDev.Activities.Tests.TestKit;

/// <summary>
/// Plain golden files (Verify is banned): <c>Golden/{name}</c> next to this project. Set <c>AUTODEV_UPDATE_GOLDEN=1</c> to
/// rewrite them after an intended rendering change, then review the diff.
/// </summary>
internal static class Golden
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static void AssertMatches(string name, JsonNode actual) => AssertMatches(name, actual.ToJsonString(Indented) + "\n");

    public static void AssertMatches(string name, string actual)
    {
        string path = Path.Combine(ProjectDirectory(), "Golden", name);
        if (Environment.GetEnvironmentVariable("AUTODEV_UPDATE_GOLDEN") == "1")
        {
            File.WriteAllText(path, actual);
            return;
        }
        Assert.True(File.Exists(path), $"Missing golden file {name}; run with AUTODEV_UPDATE_GOLDEN=1 and review it.");
        Assert.Equal(File.ReadAllText(path).ReplaceLineEndings("\n"), actual.ReplaceLineEndings("\n"));
    }

    public static string Fixture(string relative) => File.ReadAllText(Path.Combine(ProjectDirectory(), "Fixtures", relative));

    private static string ProjectDirectory([CallerFilePath] string here = "") => Path.GetDirectoryName(Path.GetDirectoryName(here))!;
}
