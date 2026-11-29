using AutoDev.Activities.Integrations.Ingest;
using AutoDev.Activities.Tests.TestKit;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoDev.Activities.Tests.Ingest;

/// <summary>
/// <c>ScanOutbound</c> over an <c>impl.changeset</c> before the commit (spec Sections 6.4 and 9.1, review finding HYG-2):
/// it scans what the commit publishes, the added lines and new file contents, file by file. Removed lines and context
/// already live in the repository, so they never block.
/// </summary>
public sealed class CommitDlpTests
{
    private readonly TestStores _stores = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IngestActivities Activities() => new(new RawBodyReader(_stores.Blobs), _stores.Artifacts, _stores.Writer, _stores.Idempotency, _stores.Ledger,
        _stores.Guardrails, _stores.Time, NullLogger<IngestActivities>.Instance);

    private async Task<DlpResult> ScanAsync(string diff)
    {
        ArtifactRef changeset = await _stores.Writer.PutTextAsync(TestStores.Scope("40-implement"), ArtifactTypes.ImplChangeset, "test", diff, cancellationToken: Ct);
        return await Activities().ScanOutboundAsync(new OutboundScanRequest(TestStores.Scope("50-publish"), OutboundTarget.Commit, changeset, "commit:v1"));
    }

    [Fact]
    public async Task AnAddedLineWithPhiBlocksTheCommit()
    {
        DlpResult result = await ScanAsync("""
            diff --git a/tests/ShiftWindowTests.cs b/tests/ShiftWindowTests.cs
            index 2a2a2a2..4c4c4c4 100644
            --- a/tests/ShiftWindowTests.cs
            +++ b/tests/ShiftWindowTests.cs
            @@ -1,2 +1,3 @@
             class ShiftWindowTests
             {
            +    const string Mrn = "MRN 00482913";

            """);
        Assert.Equal(DlpVerdict.Blocked, result.Verdict);
        Assert.Equal([EntityTypes.Mrn], result.FindingTypes);
    }

    [Fact]
    public async Task NewFileContentIsScanned()
    {
        DlpResult result = await ScanAsync("""
            diff --git a/tests/fixtures/shift.json b/tests/fixtures/shift.json
            new file mode 100644
            index 0000000..4c4c4c4
            --- /dev/null
            +++ b/tests/fixtures/shift.json
            @@ -0,0 +1,3 @@
            +{
            +  "worker": "SSN 512-44-8790"
            +}

            """);
        Assert.Equal(DlpVerdict.Blocked, result.Verdict);
        Assert.Equal([EntityTypes.Ssn], result.FindingTypes);
    }

    [Fact]
    public async Task RemovedAndContextLinesDoNotBlock()
    {
        // The commit removes a line holding PHI that is already in the repository, next to unchanged context that has some.
        DlpResult result = await ScanAsync("""
            diff --git a/tests/ShiftWindowTests.cs b/tests/ShiftWindowTests.cs
            index 2a2a2a2..4c4c4c4 100644
            --- a/tests/ShiftWindowTests.cs
            +++ b/tests/ShiftWindowTests.cs
            @@ -1,3 +1,3 @@
             // Fixture owner: SSN 512-44-8790
            -    const string Mrn = "MRN 00482913";
            +    const string Mrn = "[MRN_1]";
             }

            """);
        Assert.Equal(DlpVerdict.Clean, result.Verdict);
    }

    [Fact]
    public async Task PatientContextIsJudgedFilePerFile()
    {
        // "clinical" in one file must not turn the unit vocabulary of another file into quasi-identifiers.
        DlpResult result = await ScanAsync("""
            diff --git a/docs/clinical-review.md b/docs/clinical-review.md
            index 2a2a2a2..4c4c4c4 100644
            --- a/docs/clinical-review.md
            +++ b/docs/clinical-review.md
            @@ -1 +1,2 @@
             # Review
            +The clinical review signs off on the change.
            diff --git a/src/Specialties.cs b/src/Specialties.cs
            index 3b3b3b3..5d5d5d5 100644
            --- a/src/Specialties.cs
            +++ b/src/Specialties.cs
            @@ -1 +1,2 @@
             enum Specialty {
            +    ICU, Telemetry, Oncology }

            """);
        Assert.Equal(DlpVerdict.Clean, result.Verdict);
    }

    [Fact]
    public async Task ADiffLikeLineInsideAHunkIsContentNotAHeader()
    {
        // An added line that starts with "++" is still added content; the hunk counts tell it apart from a file header.
        DlpResult result = await ScanAsync("""
            diff --git a/notes.txt b/notes.txt
            index 2a2a2a2..4c4c4c4 100644
            --- a/notes.txt
            +++ b/notes.txt
            @@ -1 +1,2 @@
             notes
            +++ SSN 512-44-8790

            """);
        Assert.Equal(DlpVerdict.Blocked, result.Verdict);
    }

    [Fact]
    public async Task TextThatIsNotADiffIsScannedWhole()
    {
        DlpResult result = await ScanAsync("const string Ssn = \"512-44-8790\";");
        Assert.Equal(DlpVerdict.Blocked, result.Verdict);
    }
}
