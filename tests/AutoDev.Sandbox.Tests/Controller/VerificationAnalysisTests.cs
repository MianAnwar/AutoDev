using System.Text;
using System.Text.Json;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Model;
using AutoDev.Data;
using AutoDev.Data.Artifacts;
using AutoDev.Sandbox.Controller;
using AutoDev.Sandbox.Controller.Activities;
using AutoDev.Sandbox.Controller.Client;
using AutoDev.Sandbox.Controller.Lifecycle;
using AutoDev.Sandbox.Controller.Provisioning;
using AutoDev.Sandbox.Controller.Repos;
using AutoDev.Sandbox.Controller.Verification;
using AutoDev.Sandbox.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AutoDev.Sandbox.Tests.Controller;

/// <summary>Repro test selection and changed pre-existing assertions (spec Sections 5.3 and 6.1).</summary>
public sealed class VerificationAnalysisTests
{
    private const string ReproPatch = """
        diff --git a/tests/App.Tests/ReproTests.cs b/tests/App.Tests/ReproTests.cs
        new file mode 100644
        --- /dev/null
        +++ b/tests/App.Tests/ReproTests.cs
        @@ -0,0 +1,5 @@
        +public class ReproTests
        +{
        +    [Fact]
        +    public void Overflows() => Assert.Throws<System.OverflowException>(() => App.Calculator.Add(int.MaxValue, 1));
        +}
        """;

    private const string MethodOnlyPatch = """
        diff --git a/tests/App.Tests/CalculatorTests.cs b/tests/App.Tests/CalculatorTests.cs
        --- a/tests/App.Tests/CalculatorTests.cs
        +++ b/tests/App.Tests/CalculatorTests.cs
        @@ -3,2 +3,5 @@ public class CalculatorTests
             public void Adds() => Assert.Equal(3, App.Calculator.Add(1, 2));
        +    [Fact]
        +    public void HandlesNegatives() => Assert.Equal(-1, App.Calculator.Add(1, -2));
         }
        """;

    private const string Changeset = """
        diff --git a/tests/App.Tests/CalculatorTests.cs b/tests/App.Tests/CalculatorTests.cs
        --- a/tests/App.Tests/CalculatorTests.cs
        +++ b/tests/App.Tests/CalculatorTests.cs
        @@ -1,6 +1,6 @@
         public class CalculatorTests
         {
             [Fact]
        -    public void Adds() => Assert.Equal(3, App.Calculator.Add(1, 2));
        +    public void Adds() => Assert.Equal(4, App.Calculator.Add(1, 2));
        -    public void Rounds() => Assert.Equal(2, App.Calculator.Round(1.5));
        +    public void Rounds() => Assert.Equal(1, App.Calculator.Round(1.5));
         }
        diff --git a/tests/App.Tests/NewTests.cs b/tests/App.Tests/NewTests.cs
        new file mode 100644
        --- /dev/null
        +++ b/tests/App.Tests/NewTests.cs
        @@ -0,0 +1 @@
        +public class NewTests { [Fact] public void X() => Assert.True(true); }
        diff --git a/src/App/Calculator.cs b/src/App/Calculator.cs
        --- a/src/App/Calculator.cs
        +++ b/src/App/Calculator.cs
        @@ -1 +1 @@
        -// Assert.Equal is mentioned here but this is not a test file
        +// changed
        """;

    [Fact]
    public void ReproFilterTargetsNewTestClasses() =>
        Assert.Equal("FullyQualifiedName~.ReproTests.", ReproTestSelector.Filter(ReproPatch));

    [Fact]
    public void ReproFilterFallsBackToNewTestMethods() =>
        Assert.Equal("Name=HandlesNegatives", ReproTestSelector.Filter(MethodOnlyPatch));

    [Fact]
    public void PatchWithoutTestsHasNoFilter() =>
        Assert.Null(ReproTestSelector.Filter("diff --git a/README.md b/README.md\n--- a/README.md\n+++ b/README.md\n@@ -1 +1 @@\n-a\n+b\n"));

    [Fact]
    public void SubmittedReproTestNamesBecomeAnExactFilter()
    {
        Assert.Equal("FullyQualifiedName=App.Tests.ReproTests.Overflows",
            ReproTestSelector.FilterFor(["App.Tests.ReproTests.Overflows", "App.Tests.ReproTests.Overflows"], ReproPatch));
        Assert.Equal("FullyQualifiedName=App.Tests.CalculatorTests.HandlesNegatives|FullyQualifiedName=App.Tests.Outer+ReproTests.Overflows",
            ReproTestSelector.FilterFor(["App.Tests.CalculatorTests.HandlesNegatives", "App.Tests.Outer+ReproTests.Overflows"], MethodOnlyPatch + "\n" + ReproPatch));
    }

    [Theory]
    [InlineData("App.Tests.CalculatorTests.Adds")]
    [InlineData("Overflows")]
    [InlineData("App.Tests.ReproTests.Overflows|Name~Adds")]
    [InlineData("App.Tests.ReproTests.Overflows&FullyQualifiedName!=x")]
    [InlineData("App.Tests.ReproTests.Overflows(1)")]
    [InlineData("App.Tests.ReproTests.Overflows ")]
    [InlineData("App..ReproTests.Overflows")]
    [InlineData("")]
    public void SubmittedNamesMustBePlainAndAddedByThePatch(string name) =>
        Assert.Null(ReproTestSelector.FilterFor(["App.Tests.ReproTests.Overflows", name], ReproPatch));

    [Fact]
    public void TooManyOrNoSubmittedNamesGiveNoFilter()
    {
        Assert.Null(ReproTestSelector.FilterFor([], ReproPatch));
        Assert.Null(ReproTestSelector.FilterFor(Enumerable.Repeat("App.Tests.ReproTests.Overflows", ReproTestSelector.MaxTerms + 1).ToList(), ReproPatch));
    }

    [Fact]
    public async Task ConfirmReproRecordsSubmittedNamesThePatchDoesNotAddAsUnverified()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var options = Options.Create(new SandboxOptions { RunTokenKey = Convert.ToBase64String(new byte[32]) });
        var store = new ArtifactStore(new InMemoryBlobBackend(), new InMemoryArtifactIndex(), Options.Create(new ArtifactStoreOptions()));
        var provisioner = new FakeSandboxProvisioner();
        var git = new GitProcess(options);
        var lifecycle = new SandboxLifecycle(provisioner, new GitRepoFetcher(git, new LocalRepoRemote(options), new BundleCache(options), options, TimeProvider.System),
            new SandboxdConnector(options, new ConfigurationRunTokenKeyProvider(options), allowPlainHttp: true), store, SamplePolicy.Source, options, TimeProvider.System, NullLogger<SandboxLifecycle>.Instance);
        var runner = new VerificationRunner(lifecycle, store, new ArtifactWriter(store, TimeProvider.System), options, NullLogger<VerificationRunner>.Instance);
        var scope = new ArtifactScope("ssi-core", "AD-2026-004211", DateTimeOffset.UtcNow, StoragePhases.Investigate, "a1");
        ArtifactRef patch = (await store.PutAsync(new ArtifactWrite(scope, ArtifactTypes.ReproPatch, new ManifestProducer("agent", "reproducer", "1"), scope.CaseOpenedAt,
            DataClass: DataClasses.InternalCode), Encoding.UTF8.GetBytes(ReproPatch), ct)).Ref;
        var pin = new RepoPin(new RepoId("ssi", "sample-service"), "main", new string('a', 40), scope.CaseOpenedAt);

        ReproConfirmation confirmation = await runner.ConfirmReproAsync(new ReproConfirmRequest(scope, pin, patch) { ReproTestNames = ["App.Tests.CalculatorTests.Adds"] }, ct);

        Assert.Equal((ReproStatus.Unverified, 0, false), (confirmation.Status, confirmation.FailedRuns, confirmation.FailedByAssertion));
        using JsonDocument result = JsonDocument.Parse(await store.GetContentAsync(confirmation.ResultRef, ct));
        Assert.Equal("submitted", result.RootElement.GetProperty("filterSource").GetString());
        Assert.Equal("invalid_test_names", result.RootElement.GetProperty("reason").GetString());
        Assert.Empty(provisioner.Uploads);
    }

    [Fact]
    public void ChangedPreExistingAssertionsMustBeListed()
    {
        byte[] option = Encoding.UTF8.GetBytes("""{"expectedTestChanges":[{"test":"CalculatorTests.Adds","oldExpected":"Equal(3","newExpected":"Equal(4","reason":"spec change"}]}""");
        IReadOnlyList<AssertionChange> changes = AssertionChangeAnalyzer.Analyze(Changeset, AssertionChangeAnalyzer.ParseExpected(option));
        Assert.Equal(2, changes.Count);
        Assert.All(changes, c => Assert.Equal("tests/App.Tests/CalculatorTests.cs", c.Path));
        Assert.True(changes[0].Listed);
        Assert.False(changes[1].Listed);
    }

    [Fact]
    public void WithoutAnApprovedOptionEveryChangeIsUnlisted() =>
        Assert.All(AssertionChangeAnalyzer.Analyze(Changeset, AssertionChangeAnalyzer.ParseExpected(null)), c => Assert.False(c.Listed));

    [Fact]
    public void VerificationRunIdsAreDeterministicAndLabelSafe()
    {
        string id = VerificationRunner.VerificationRunId("verify", "7c1e9a4", "abc");
        Assert.Equal(id, VerificationRunner.VerificationRunId("verify", "7c1e9a4", "abc"));
        Assert.NotEqual(id, VerificationRunner.VerificationRunId("repro", "7c1e9a4", "abc"));
        Assert.Matches("^vr_[0-9a-f]{24}$", id);
    }
}
