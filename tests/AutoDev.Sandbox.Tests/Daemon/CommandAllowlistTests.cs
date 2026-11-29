extern alias sandboxd;

using sandboxd::AutoDev.Sandbox.Daemon.Execution;

namespace AutoDev.Sandbox.Tests.Daemon;

/// <summary><c>run_command(argv)</c> grammar re-checked by <c>sandboxd</c> (spec Section 5.3).</summary>
public sealed class CommandAllowlistTests
{
    [Theory]
    [InlineData("dotnet", "build")]
    [InlineData("dotnet", "test", "--filter", "FullyQualifiedName~Calculator")]
    [InlineData("dotnet", "build", "/p:Configuration=Release")]
    [InlineData("dotnet", "list", "package")]
    [InlineData("git", "log", "-n", "5", "--", "src/App")]
    [InlineData("git", "diff", "HEAD")]
    [InlineData("rg", "-n", "Calculator", "src")]
    [InlineData("cat", "src/App/Calculator.cs")]
    [InlineData("wc", "-l", "README.md")]
    public void AllowedCommands(params string[] argv) => Assert.Null(CommandAllowlist.Check(argv));

    [Theory]
    [InlineData("bash", "-c", "id")]
    [InlineData("sh", "-c", "id")]
    [InlineData("/usr/bin/git", "log")]
    [InlineData("./dotnet", "build")]
    [InlineData("curl", "https://example.com")]
    [InlineData("dotnet", "msbuild")]
    [InlineData("dotnet", "run")]
    [InlineData("dotnet", "exec", "x.dll")]
    [InlineData("dotnet", "tool", "run", "x")]
    [InlineData("dotnet", "build", "-p:PreBuildEvent=Exec")]
    [InlineData("dotnet", "build", "/p:Foo=MyExecTask")]
    [InlineData("dotnet", "build", "-p", "Foo=Exec")]
    [InlineData("dotnet", "build", "@evil.rsp")]
    [InlineData("git", "-c", "core.pager=sh", "log")]
    [InlineData("git", "log", "-c")]
    [InlineData("git", "log", "--exec-path=/tmp")]
    [InlineData("git", "diff", "--no-index", "a", "b")]
    [InlineData("git", "blame", "--contents", "x", "y")]
    [InlineData("git", "diff", "--output=x")]
    [InlineData("git", "commit", "-m", "x")]
    [InlineData("git", "push")]
    [InlineData("rg", "--pre", "sh", "x")]
    [InlineData("rg", "--pre=sh", "x")]
    [InlineData("rg", "-iz", "x")]
    [InlineData("cat", "/etc/passwd")]
    [InlineData("cat", "../outside")]
    [InlineData("cat", "~/x")]
    [InlineData("ls", "|", "sh")]
    [InlineData("cat", "x;", "&&")]
    [InlineData("cat", "$(id)")]
    public void DeniedCommands(params string[] argv) => Assert.NotNull(CommandAllowlist.Check(argv));

    [Fact]
    public void EmptyAndControlCharactersAreDenied()
    {
        Assert.NotNull(CommandAllowlist.Check([]));
        Assert.NotNull(CommandAllowlist.Check(["cat", "a\nb"]));
    }
}
