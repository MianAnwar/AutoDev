namespace AutoDev.Integration.Tests.Support;

/// <summary>
/// The <c>dotnet</c> that the in-process <c>sandboxd</c> runs (its <c>ToolPaths:dotnet</c>): restore, build and format
/// succeed; <c>test</c> writes one VSTest TRX for the fixture's tests, computed from the workspace, so <c>sandboxd</c>'s
/// process runner, TRX parser and failure classification run for real without a .NET build. The repro test fails by
/// assertion while <c>ShiftService</c> still floors, and passes once it rounds.
/// </summary>
internal static class FakeToolchain
{
    private const string Script = """
        #!/bin/bash
        # AutoDev integration tests: a stand-in for dotnet inside the Local sandbox.
        set -u
        [ "${1:-}" = "test" ] || exit 0
        results=""
        filter=""
        while [ $# -gt 0 ]; do
          case "$1" in
            --results-directory) results="$2"; shift ;;
            --filter) filter="$2"; shift ;;
          esac
          shift
        done
        [ -n "$results" ] || exit 2
        mkdir -p "$results"
        rows=""
        failed=0
        add() {
          local fq="$1" class="$2" outcome="$3"
          if [ -n "$filter" ] && [[ "$filter" != *"$fq"* ]] && [[ "$filter" != *".$class."* ]]; then return; fi
          if [ "$outcome" = "Failed" ]; then
            failed=$((failed + 1))
            rows="$rows<UnitTestResult testName=\"$fq\" outcome=\"Failed\"><Output><ErrorInfo><Message>Assert.Equal() Failure: Values differ</Message><StackTrace>at Xunit.Assert.Equal</StackTrace></ErrorInfo></Output></UnitTestResult>"
          else
            rows="$rows<UnitTestResult testName=\"$fq\" outcome=\"Passed\" />"
          fi
        }
        if [ -f tests/Timekeeping.Api.Tests/ShiftServiceTests.cs ]; then
          add Timekeeping.Api.Tests.ShiftServiceTests.Whole_hours_are_unchanged ShiftServiceTests Passed
        fi
        if [ -f tests/Timekeeping.Api.Tests/ShiftRoundingTests.cs ]; then
          if grep -q "Math.Floor" src/Timekeeping.Api/Shifts/ShiftService.cs; then outcome=Failed; else outcome=Passed; fi
          add Timekeeping.Api.Tests.ShiftRoundingTests.Rounds_to_nearest_quarter_hour ShiftRoundingTests "$outcome"
        fi
        printf '<?xml version="1.0" encoding="utf-8"?><TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Results>%s</Results></TestRun>' "$rows" > "$results/results.trx"
        [ "$failed" -eq 0 ]

        """;

    /// <summary>Writes the executable script into <paramref name="folder"/> and returns its absolute path.</summary>
    public static string Write(string folder)
    {
        string path = Path.Join(folder, "dotnet");
        File.WriteAllText(path, Script);
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }
}
