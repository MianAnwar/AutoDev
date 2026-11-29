using AutoDev.Sandbox.Protocol;
using AutoDev.Sandbox.Tests.Support;

namespace AutoDev.Sandbox.Tests.EndToEnd;

/// <summary>
/// <c>sandboxd</c> enforces the PHI-fixture deny-list bound in <c>BindRequest.denied_read_globs</c> (spec Sections 5.3 and
/// 9.1; finding HYG-1), judged on the resolved real path: <c>read_file</c>, <c>list_dir</c>, the git read tools,
/// <c>git &lt;rev&gt;:&lt;path&gt;</c> and path arguments of <c>run_command</c>, and a per-file skip in <c>search_code</c>.
/// The repository holds synthetic fixtures only.
/// </summary>
public sealed class PhiFixtureDenyListTests : IAsyncLifetime
{
    private const string Marker = PhiFixtures.Marker;
    private readonly TempDirectory _temp = new();
    private GitRepoFixture _repo = null!;
    private BoundSandboxd? _sandbox;

    public ValueTask InitializeAsync()
    {
        _repo = PhiFixtures.Repo(_temp);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        if (_sandbox is not null) await _sandbox.DisposeAsync();
        _temp.Dispose();
    }

    [Fact]
    public async Task ReadFileOfADeniedPathIsRefused()
    {
        Sandboxd.SandboxdClient client = await StartAsync(PhiFixtures.PolicyDenyList);

        await PhiFixtures.AssertDenied(client.ReadFileAsync(new ReadFileRequest { Context = Context(), Path = "tests/fixtures/phi/x.json" }, cancellationToken: Ct).ResponseAsync);
        await PhiFixtures.AssertDenied(client.ReadFileAsync(new ReadFileRequest { Context = Context(), Path = "tests/App.Tests/TestData/Patients/p1.json" }, cancellationToken: Ct).ResponseAsync);
        await PhiFixtures.AssertDenied(client.ReadFileAsync(new ReadFileRequest { Context = Context(), Path = "src/App/sample.phi.json" }, cancellationToken: Ct).ResponseAsync);
        // Case does not matter, and a missing file in a denied folder is refused rather than reported missing.
        await PhiFixtures.AssertDenied(client.ReadFileAsync(new ReadFileRequest { Context = Context(), Path = "tests/Fixtures/PHI/x.json" }, cancellationToken: Ct).ResponseAsync);
        await PhiFixtures.AssertDenied(client.ReadFileAsync(new ReadFileRequest { Context = Context(), Path = "tests/fixtures/phi/missing.json" }, cancellationToken: Ct).ResponseAsync);
        await PhiFixtures.AssertDenied(client.EditAsync(new EditRequest { Context = Context(), Command = EditCommand.View, Path = "tests/fixtures/phi/x.json" }, cancellationToken: Ct).ResponseAsync);
        // Ordinary files stay readable.
        Assert.Equal("Fixtures for the parser tests.", (await client.ReadFileAsync(new ReadFileRequest { Context = Context(), Path = "tests/fixtures/readme.txt" }, cancellationToken: Ct)).Content);
    }

    [Fact]
    public async Task ASymlinkIntoADeniedPathIsJudgedOnItsRealPath()
    {
        Sandboxd.SandboxdClient client = await StartAsync(PhiFixtures.PolicyDenyList);

        await PhiFixtures.AssertDenied(client.ReadFileAsync(new ReadFileRequest { Context = Context(), Path = "tests/patient.json" }, cancellationToken: Ct).ResponseAsync);
        await PhiFixtures.AssertDenied(client.ReadFileAsync(new ReadFileRequest { Context = Context(), Path = "tests/data/x.json" }, cancellationToken: Ct).ResponseAsync);
        await PhiFixtures.AssertDenied(client.ListDirAsync(new ListDirRequest { Context = Context(), Path = "tests/data" }, cancellationToken: Ct).ResponseAsync);
        await PhiFixtures.AssertDenied(client.GitBlameAsync(new GitBlameRequest { Context = Context(), Path = "tests/patient.json", StartLine = 1, EndLine = 1 }, cancellationToken: Ct).ResponseAsync);
        await PhiFixtures.AssertDenied(client.RunCommandAsync(Command("cat", "tests/patient.json"), cancellationToken: Ct).ResponseAsync);
        await PhiFixtures.AssertDenied(client.RunCommandAsync(Command("head", "-n", "1", "tests/data/x.json"), cancellationToken: Ct).ResponseAsync);
        // A working directory inside the denied folder is refused too.
        RunCommandRequest inside = Command("cat", "x.json");
        inside.WorkingDirectory = "tests/data";
        await PhiFixtures.AssertDenied(client.RunCommandAsync(inside, cancellationToken: Ct).ResponseAsync);
    }

    [Fact]
    public async Task GitRevisionPathsAndPathArgumentsAreRefused()
    {
        Sandboxd.SandboxdClient client = await StartAsync(PhiFixtures.PolicyDenyList);

        await PhiFixtures.AssertDenied(client.RunCommandAsync(Command("git", "show", "HEAD:tests/fixtures/phi/x.json"), cancellationToken: Ct).ResponseAsync);
        await PhiFixtures.AssertDenied(client.RunCommandAsync(Command("git", "show", "HEAD:./tests/fixtures/phi/x.json"), cancellationToken: Ct).ResponseAsync);
        await PhiFixtures.AssertDenied(client.RunCommandAsync(Command("git", "log", "-L1,1:src/App/sample.phi.json"), cancellationToken: Ct).ResponseAsync);
        await PhiFixtures.AssertDenied(client.RunCommandAsync(Command("git", "log", "-p", "--", "tests/fixtures/phi"), cancellationToken: Ct).ResponseAsync);
        await PhiFixtures.AssertDenied(client.RunCommandAsync(Command("git", "blame", "tests/patient.json"), cancellationToken: Ct).ResponseAsync);
        await PhiFixtures.AssertDenied(client.GitShowAsync(new GitShowRequest { Context = Context(), Sha = _repo.Sha, Path = "tests/fixtures/phi/x.json" }, cancellationToken: Ct).ResponseAsync);
        await PhiFixtures.AssertDenied(client.GitLogAsync(new GitLogRequest { Context = Context(), Path = "tests/App.Tests/TestData/Patients/p1.json" }, cancellationToken: Ct).ResponseAsync);
        await PhiFixtures.AssertDenied(client.GitBlameAsync(new GitBlameRequest { Context = Context(), Path = "src/App/sample.phi.json", StartLine = 1, EndLine = 1 }, cancellationToken: Ct).ResponseAsync);

        // Whole-commit output leaves the denied files out but keeps the rest.
        string show = (await client.RunCommandAsync(Command("git", "show", "HEAD"), cancellationToken: Ct)).Stdout;
        Assert.Contains("src/App/Notes.md", show, StringComparison.Ordinal);
        Assert.DoesNotContain($"{Marker} one", show, StringComparison.Ordinal);
        Assert.DoesNotContain($"{Marker} two", show, StringComparison.Ordinal);
        Assert.DoesNotContain($"{Marker} three", show, StringComparison.Ordinal);
        string log = (await client.RunCommandAsync(Command("git", "log", "-p", "--", "tests"), cancellationToken: Ct)).Stdout;
        Assert.Contains("tests/fixtures/readme.txt", log, StringComparison.Ordinal);
        Assert.DoesNotContain(Marker, log, StringComparison.Ordinal);
        string rpc = (await client.GitShowAsync(new GitShowRequest { Context = Context(), Sha = _repo.Sha }, cancellationToken: Ct)).Text;
        Assert.Contains("src/App/Notes.md", rpc, StringComparison.Ordinal);
        Assert.DoesNotContain($"{Marker} one", rpc, StringComparison.Ordinal);
        // A blob outside the deny-list is still shown.
        Assert.Contains("Calculator", (await client.RunCommandAsync(Command("git", "show", "HEAD:src/App/Calculator.cs"), cancellationToken: Ct)).Stdout, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SearchSkipsDeniedFiles()
    {
        Sandboxd.SandboxdClient client = await StartAsync(PhiFixtures.PolicyDenyList);

        SearchCodeReply all = await client.SearchCodeAsync(new SearchCodeRequest { Context = Context(), Query = Marker }, cancellationToken: Ct);
        Assert.Equal(["src/App/Notes.md"], all.Hits.Select(h => h.Path));
        SearchCodeReply fixtures = await client.SearchCodeAsync(new SearchCodeRequest { Context = Context(), Query = Marker, PathGlob = "tests/**" }, cancellationToken: Ct);
        Assert.Empty(fixtures.Hits);
    }

    [Fact]
    public async Task ListDirRefusesADeniedFolderAndHidesDeniedEntries()
    {
        Sandboxd.SandboxdClient client = await StartAsync(PhiFixtures.PolicyDenyList);

        await PhiFixtures.AssertDenied(client.ListDirAsync(new ListDirRequest { Context = Context(), Path = "tests/fixtures/phi" }, cancellationToken: Ct).ResponseAsync);
        ListDirReply fixtures = await client.ListDirAsync(new ListDirRequest { Context = Context(), Path = "tests/fixtures" }, cancellationToken: Ct);
        Assert.Equal(["readme.txt"], fixtures.Entries.Select(e => e.Name));
        ListDirReply app = await client.ListDirAsync(new ListDirRequest { Context = Context(), Path = "src/App" }, cancellationToken: Ct);
        Assert.DoesNotContain("sample.phi.json", app.Entries.Select(e => e.Name));
        Assert.Contains("Notes.md", app.Entries.Select(e => e.Name));
    }

    [Fact]
    public async Task DeniedPathsCannotBeWrittenEither()
    {
        Sandboxd.SandboxdClient client = await StartAsync(PhiFixtures.PolicyDenyList);

        await PhiFixtures.AssertDenied(client.EditAsync(new EditRequest { Context = Context(), Command = EditCommand.StrReplace, Path = "tests/fixtures/phi/x.json", OldStr = "one", NewStr = "1" },
            cancellationToken: Ct).ResponseAsync);
        await PhiFixtures.AssertDenied(client.WriteFileAsync(new WriteFileRequest { Context = Context(), Path = "tests/fixtures/phi/new.json", Content = "{}" }, cancellationToken: Ct).ResponseAsync);
    }

    [Fact]
    public async Task AnEmptyDenyListRestrictsNothing()
    {
        Sandboxd.SandboxdClient client = await StartAsync([]);

        Assert.Contains(Marker, (await client.ReadFileAsync(new ReadFileRequest { Context = Context(), Path = "tests/patient.json" }, cancellationToken: Ct)).Content, StringComparison.Ordinal);
        Assert.Contains(Marker, (await client.RunCommandAsync(Command("git", "show", "HEAD:tests/fixtures/phi/x.json"), cancellationToken: Ct)).Stdout, StringComparison.Ordinal);
        Assert.Equal(4, (await client.SearchCodeAsync(new SearchCodeRequest { Context = Context(), Query = Marker }, cancellationToken: Ct)).Hits.Count);
        Assert.Contains("phi", (await client.ListDirAsync(new ListDirRequest { Context = Context(), Path = "tests/fixtures" }, cancellationToken: Ct)).Entries.Select(e => e.Name));
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<Sandboxd.SandboxdClient> StartAsync(string[] denied)
    {
        _sandbox = await BoundSandboxd.StartAsync(_temp, _repo, WorkspaceMode.Writable, denied, Ct);
        return _sandbox.Client;
    }

    private CallContext Context() => _sandbox!.Context();

    private RunCommandRequest Command(params string[] argv)
    {
        var request = new RunCommandRequest { Context = Context() };
        request.Argv.AddRange(argv);
        return request;
    }
}
