using System.Diagnostics;
using AutoDev.Contracts;

namespace AutoDev.Integration.Tests.Support;

/// <summary>
/// A real git repository standing in for <c>ssi/timekeeping-api</c> (the sample policy's allowlisted repo): one commit
/// on <c>main</c> whose <c>ShiftService</c> floors billable hours instead of rounding them to the nearest quarter hour.
/// </summary>
internal sealed class TimekeepingRepo
{
    public static readonly RepoId Repo = new("ssi", "timekeeping-api");

    public const string Service = "src/Timekeeping.Api/Shifts/ShiftService.cs";
    public const string ServiceLines = "11";
    public const string BuggyLine = "        return Math.Floor(hours * 4) / 4;";
    public const string FixedLine = "        return Math.Round(hours * 4, MidpointRounding.AwayFromZero) / 4;";
    public const string ReproTestPath = "tests/Timekeeping.Api.Tests/ShiftRoundingTests.cs";
    public const string ReproTestName = "Timekeeping.Api.Tests.ShiftRoundingTests.Rounds_to_nearest_quarter_hour";

    public const string ReproTest = """
        namespace Timekeeping.Api.Tests;

        public class ShiftRoundingTests
        {
            [Fact]
            public void Rounds_to_nearest_quarter_hour() => Assert.Equal(7.75m, Timekeeping.Api.Shifts.ShiftService.BillableHours(7.7m));
        }

        """;

    /// <summary>The files of the base commit (line 9 of the service is the defect).</summary>
    public static IReadOnlyDictionary<string, string> Files { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["README.md"] = "# Timekeeping API\n",
        [Service] = $$"""
            namespace Timekeeping.Api.Shifts;

            /// <summary>Shift hour arithmetic.</summary>
            public static class ShiftService
            {
                /// <summary>Billable hours, rounded to the nearest quarter hour.</summary>
                public static decimal BillableHours(decimal hours)
                {
            {{BuggyLine}}
                }
            }

            """,
        ["src/Timekeeping.Api/Timekeeping.Api.csproj"] = "<Project Sdk=\"Microsoft.NET.Sdk\" />\n",
        ["tests/Timekeeping.Api.Tests/ShiftServiceTests.cs"] = """
            namespace Timekeeping.Api.Tests;

            public class ShiftServiceTests
            {
                [Fact]
                public void Whole_hours_are_unchanged() => Assert.Equal(8m, Timekeeping.Api.Shifts.ShiftService.BillableHours(8m));
            }

            """,
        ["tests/Timekeeping.Api.Tests/Timekeeping.Api.Tests.csproj"] = "<Project Sdk=\"Microsoft.NET.Sdk\" />\n",
    };

    private TimekeepingRepo(string path, string sha) => (Path, Sha) = (path, sha);

    /// <summary>The working copy (the Local repo source of <c>repo-fetcher</c>).</summary>
    public string Path { get; }

    /// <summary>The base commit SHA that <c>PinRepo</c> pins.</summary>
    public string Sha { get; }

    /// <summary>Creates the repository under <paramref name="path"/>.</summary>
    public static TimekeepingRepo Create(string path)
    {
        Directory.CreateDirectory(path);
        Git(path, "init", "--quiet", "--initial-branch=main");
        foreach ((string name, string content) in Files)
        {
            string full = System.IO.Path.Join(path, name);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
        }
        Git(path, "add", "-A");
        Git(path, "commit", "--quiet", "-m", "Timekeeping API");
        return new TimekeepingRepo(path, Git(path, "rev-parse", "HEAD").Trim());
    }

    private static string Git(string directory, params string[] arguments)
    {
        var info = new ProcessStartInfo("git") { WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (string argument in arguments) info.ArgumentList.Add(argument);
        info.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        info.Environment["GIT_CONFIG_GLOBAL"] = "/dev/null";
        info.Environment["GIT_AUTHOR_NAME"] = info.Environment["GIT_COMMITTER_NAME"] = "Test";
        info.Environment["GIT_AUTHOR_EMAIL"] = info.Environment["GIT_COMMITTER_EMAIL"] = "test@example.invalid";
        using Process process = Process.Start(info)!;
        string stdout = process.StandardOutput.ReadToEnd();
        string stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode == 0 ? stdout : throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed: {stderr}");
    }
}
