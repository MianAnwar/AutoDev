using System.Text;
using AutoDev.Sandbox.Controller.Repos;

namespace AutoDev.Sandbox.Tests.Controller;

/// <summary><c>ValidateEvidence</c>: line ranges exist at the SHA and quote hashes match (spec Sections 2.3 row 15 and 5.3).</summary>
public sealed class EvidenceValidatorTests
{
    private const string Sha = "7c1e9a4f0d2b6c8e1a3f5b7d9e0c2a4f6b8d0e1f";
    private static readonly string[] CalculatorLines = ["namespace App;", "", "public static class Calculator", "{", "    public static int Add(int a, int b) => a + b;", "}"];

    private sealed class Snapshot : IRepoSnapshot
    {
        public Task<string[]?> ReadLinesAsync(string path, CancellationToken cancellationToken) =>
            Task.FromResult(path == "src/App/Calculator.cs" ? CalculatorLines : null);

        public Task<bool> ExistsAsync(string path, CancellationToken cancellationToken) =>
            Task.FromResult(path is "src/App/Calculator.cs" or "src/App");
    }

    [Fact]
    public async Task ValidCitationsPassAndInvalidOnesAreDroppedWithAReason()
    {
        string quote = EvidenceValidator.QuoteSha256(CalculatorLines, 3, 5);
        string report = $$"""
            {"status":"localized","suspects":[
              {"id":"s1","path":"src/App/Calculator.cs","lines":"3-5","sha":"7c1e9a4","claim":"overflow","quoteSha256":"{{quote}}"},
              {"id":"s2","path":"src/App/Calculator.cs","lines":[5,5]},
              {"id":"s3","path":"src/App/Calculator.cs","lines":"5-40"},
              {"id":"s4","path":"src/App/Calculator.cs","lines":"3-5","quoteSha256":"{{new string('0', 64)}}"},
              {"id":"s5","path":"src/App/Calculator.cs","lines":"3","sha":"deadbee"},
              {"id":"s6","path":"src/Missing.cs","lines":"1-2"},
              {"id":"s7","path":"../etc/passwd","lines":"1"},
              {"id":"s8","path":".git/config","lines":"1"},
              {"id":"s9","path":"src/App/Calculator.cs"}
            ]}
            """;
        EvidenceCheck check = await EvidenceValidator.ValidateAsync(Encoding.UTF8.GetBytes(report), Sha, new Snapshot(), TestContext.Current.CancellationToken);
        Assert.Equal(["s1", "s2"], check.Valid.Select(c => c.Id));
        Dictionary<string, string?> reasons = check.Dropped.ToDictionary(c => c.Id, c => c.Reason);
        Assert.Equal(EvidenceValidator.BadRange, reasons["s3"]);
        Assert.Equal(EvidenceValidator.QuoteMismatch, reasons["s4"]);
        Assert.Equal(EvidenceValidator.ShaMismatch, reasons["s5"]);
        Assert.Equal(EvidenceValidator.MissingFile, reasons["s6"]);
        Assert.Equal(EvidenceValidator.BadPath, reasons["s7"]);
        Assert.Equal(EvidenceValidator.BadPath, reasons["s8"]);
        Assert.Equal(EvidenceValidator.Malformed, reasons["s9"]);
    }

    [Fact]
    public async Task TouchpointPathsMustExist()
    {
        const string report = """{"touchpoints":[{"path":"src/App/","change":"add endpoint"},{"path":"src/Nope.cs","change":"x"}]}""";
        EvidenceCheck check = await EvidenceValidator.ValidateAsync(Encoding.UTF8.GetBytes(report), Sha, new Snapshot(), TestContext.Current.CancellationToken);
        Assert.Single(check.Valid);
        Assert.Equal(EvidenceValidator.MissingFile, Assert.Single(check.Dropped).Reason);
    }

    [Fact]
    public void LinesFollowTheSandboxdRules()
    {
        Assert.Equal(["a", "b"], EvidenceValidator.Lines("a\r\nb\n"));
        Assert.Equal(["a", "", "b"], EvidenceValidator.Lines("a\n\nb"));
        Assert.Empty(EvidenceValidator.Lines(""));
    }
}
