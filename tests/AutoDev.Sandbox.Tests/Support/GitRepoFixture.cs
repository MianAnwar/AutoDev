namespace AutoDev.Sandbox.Tests.Support;

/// <summary>A real git repository with one commit, and a bundle of it (what <c>repo-fetcher</c> hands a pod).</summary>
public sealed class GitRepoFixture
{
    private GitRepoFixture(string path, string sha) => (Path, Sha) = (path, sha);

    /// <summary>The working copy.</summary>
    public string Path { get; }

    /// <summary>The commit SHA.</summary>
    public string Sha { get; }

    /// <summary>
    /// Creates a repository with <paramref name="files"/> and <paramref name="symlinks"/> (link path to relative target)
    /// committed on <c>main</c>.
    /// </summary>
    public static GitRepoFixture Create(string path, IReadOnlyDictionary<string, string> files, IReadOnlyDictionary<string, string>? symlinks = null)
    {
        Directory.CreateDirectory(path);
        Cli.Git(path, "init", "--quiet", "--initial-branch=main");
        foreach ((string name, string content) in files)
        {
            string full = System.IO.Path.Join(path, name);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
        }
        foreach ((string link, string target) in symlinks ?? new Dictionary<string, string>())
        {
            string full = System.IO.Path.Join(path, link);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
            File.CreateSymbolicLink(full, target);
        }
        Cli.Git(path, "add", "-A");
        Cli.Git(path, "commit", "--quiet", "-m", "base");
        return new GitRepoFixture(path, Cli.Git(path, "rev-parse", "HEAD").Trim());
    }

    /// <summary>Writes a bundle of HEAD into <paramref name="folder"/> and returns its file name.</summary>
    public string Bundle(string folder, string name = "base.bundle")
    {
        Cli.Git(Path, "update-ref", "refs/autodev/pin", Sha);
        Cli.Git(Path, "bundle", "create", "--quiet", System.IO.Path.Join(folder, name), "refs/autodev/pin");
        return name;
    }

    /// <summary>The default repository used by most tests.</summary>
    public static IReadOnlyDictionary<string, string> DefaultFiles { get; } = new Dictionary<string, string>
    {
        ["README.md"] = "# Sample\n",
        ["src/App/Calculator.cs"] = "namespace App;\n\npublic static class Calculator\n{\n    public static int Add(int a, int b) => a + b;\n}\n",
        ["src/App/App.csproj"] = "<Project Sdk=\"Microsoft.NET.Sdk\" />\n",
        ["tests/App.Tests/CalculatorTests.cs"] = "public class CalculatorTests\n{\n    [Fact]\n    public void Adds() => Assert.Equal(3, App.Calculator.Add(1, 2));\n}\n",
        ["tests/App.Tests/App.Tests.csproj"] = "<Project Sdk=\"Microsoft.NET.Sdk\" />\n",
        ["Directory.Build.props"] = "<Project />\n",
        ["old.txt"] = "to be renamed\nline two\n",
        ["delete-me.txt"] = "bye\n",
    };
}
