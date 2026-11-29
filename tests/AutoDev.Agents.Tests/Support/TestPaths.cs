namespace AutoDev.Agents.Tests.Support;

/// <summary>Locates the sample config and fixtures from the test output directory.</summary>
internal static class TestPaths
{
    public static string RepoRoot { get; } = Find();

    public static string PolicyDir => Path.Combine(RepoRoot, "config", "autodev-policy");

    public static string ConfigDir => Path.Combine(RepoRoot, "config", "autodev-config");

    public static string LocalDirectory => Path.Combine(RepoRoot, "config", "local", "directory.yaml");

    public static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "claude", name);

    private static string Find()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "config", "autodev-policy"))) return dir.FullName;
        throw new DirectoryNotFoundException("config/autodev-policy not found above the test directory");
    }
}
