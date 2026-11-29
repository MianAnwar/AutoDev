extern alias sandboxd;

using System.Security.Cryptography;
using System.Text;
using AutoDev.Sandbox.Tests.Support;
using Google.Protobuf;
using Grpc.Core;
using sandboxd::AutoDev.Sandbox.Daemon.Git;
using Proto = sandboxd::AutoDev.Sandbox.Protocol;

namespace AutoDev.Sandbox.Tests.Daemon;

/// <summary>
/// Git in the workspace on a real temp repository: materialize from a bundle, capture and apply patches (round trip),
/// changeset facts, conflicts and build-infrastructure restore (spec Sections 3.1, 5.3 and 5.4).
/// </summary>
public sealed class WorkspaceGitTests : IDisposable
{
    private static readonly string[] Everything = ["**"];
    private readonly TempDirectory _temp = new();
    private readonly GitRepoFixture _repo;

    public WorkspaceGitTests() => _repo = GitRepoFixture.Create(Path.Join(_temp.Path, "origin"), GitRepoFixture.DefaultFiles);

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task MaterializeChecksTheBundleHashAndSha()
    {
        DaemonParts daemon = new(_temp);
        string bundle = _repo.Bundle(daemon.Options.InboxRoot);
        var wrongHash = Assert.ThrowsAsync<RpcException>(() => daemon.Git.MaterializeAsync(Materialize(bundle, new string('0', 64)), Ct));
        Assert.Equal(StatusCode.InvalidArgument, (await wrongHash).StatusCode);

        Proto.MaterializeReply reply = await daemon.Git.MaterializeAsync(Materialize(bundle, Sha256(Path.Join(daemon.Options.InboxRoot, bundle))), Ct);
        Assert.Equal(_repo.Sha, reply.HeadSha);
        Assert.Equal(GitRepoFixture.DefaultFiles.Count, reply.Files);
        Assert.Equal(GitRepoFixture.DefaultFiles["README.md"], File.ReadAllText(daemon.At("README.md")));
        Assert.DoesNotContain("remote", File.ReadAllText(daemon.At(".git/config")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CaptureAndApplyPatchRoundTrip()
    {
        DaemonParts source = await MaterializedAsync("source");
        MutateWorkspace(source);
        Proto.PatchReply patch = await source.Git.CapturePatchAsync(Everything, Ct);
        Assert.Equal(Sha256(patch.Patch.ToByteArray()), patch.PatchSha256);
        Assert.DoesNotContain("bin/Debug", patch.Patch.ToStringUtf8(), StringComparison.Ordinal);

        DaemonParts target = await MaterializedAsync("target");
        Proto.ApplyPatchReply applied = await target.Git.ApplyPatchAsync(new Proto.ApplyPatchRequest { Patch = patch.Patch, PatchSha256 = patch.PatchSha256 }, Ct);
        Assert.True(applied.Applied);
        foreach (string file in new[] { "src/App/Calculator.cs", "tests/App.Tests/ReproTests.cs", "renamed.txt", "data.bin", "run.sh" })
            Assert.Equal(File.ReadAllBytes(source.At(file)), File.ReadAllBytes(target.At(file)));
        Assert.False(File.Exists(target.At("delete-me.txt")));
        Assert.False(File.Exists(target.At("old.txt")));
        Assert.True(File.GetUnixFileMode(target.At("run.sh")).HasFlag(UnixFileMode.UserExecute));
        Assert.Equal("src/App/Calculator.cs", new FileInfo(target.At("link")).LinkTarget);

        // The same capture from the target is byte-identical: the patch fully describes the workspace.
        Assert.Equal(patch.PatchSha256, (await target.Git.CapturePatchAsync(Everything, Ct)).PatchSha256);
    }

    [Fact]
    public async Task ChangesetCarriesPerFileFacts()
    {
        DaemonParts daemon = await MaterializedAsync("work");
        MutateWorkspace(daemon);
        Proto.ChangesetReply changeset = await daemon.Git.ExtractChangesetAsync(Everything, Ct);
        Assert.Equal(Sha256(changeset.Diff.ToByteArray()), changeset.DiffSha256);
        Dictionary<string, Proto.ChangedFile> files = changeset.Files.ToDictionary(f => f.Path);

        Assert.Equal(Proto.FileChangeKind.Modified, files["src/App/Calculator.cs"].Kind);
        Assert.Equal(1, files["src/App/Calculator.cs"].AddedLines);
        Assert.Equal(1, files["src/App/Calculator.cs"].RemovedLines);
        Assert.Equal(Proto.FileChangeKind.Added, files["tests/App.Tests/ReproTests.cs"].Kind);
        Assert.Equal(Proto.FileChangeKind.Deleted, files["delete-me.txt"].Kind);
        Assert.Equal(0, files["delete-me.txt"].SizeBytes);
        Assert.Equal(Proto.FileChangeKind.Renamed, files["renamed.txt"].Kind);
        Assert.Equal("old.txt", files["renamed.txt"].OldPath);
        Assert.True(files["data.bin"].Binary);
        Assert.Equal(4, files["data.bin"].SizeBytes);
        Assert.True(files["link"].Symlink);
        Assert.Equal("120000", files["link"].NewMode);
        Assert.Equal("100755", files["run.sh"].NewMode);
        Assert.True(files["lfs.dat"].LfsPointer);
        Assert.DoesNotContain(changeset.Files, f => f.Path.Contains("/bin/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ChangesetIsLimitedToTheWritableGlobs()
    {
        DaemonParts daemon = await MaterializedAsync("overlay");
        MutateWorkspace(daemon);
        Proto.ChangesetReply changeset = await daemon.Git.ExtractChangesetAsync(["tests/**"], Ct);
        Assert.Equal(["tests/App.Tests/ReproTests.cs"], changeset.Files.Select(f => f.Path));
        Assert.Empty((await daemon.Git.ExtractChangesetAsync([], Ct)).Files);
    }

    [Fact]
    public async Task ConflictingPatchAppliesNothing()
    {
        DaemonParts source = await MaterializedAsync("source");
        File.WriteAllText(source.At("README.md"), "# Changed by the patch\n");
        File.WriteAllText(source.At("tests/new.txt"), "new\n");
        Proto.PatchReply patch = await source.Git.CapturePatchAsync(Everything, Ct);

        DaemonParts target = await MaterializedAsync("target");
        File.WriteAllText(target.At("README.md"), "# Diverged\n");
        Proto.ApplyPatchReply reply = await target.Git.ApplyPatchAsync(new Proto.ApplyPatchRequest { Patch = patch.Patch, PatchSha256 = patch.PatchSha256 }, Ct);
        Assert.False(reply.Applied);
        Assert.Contains("README.md", reply.ConflictingPaths);
        Assert.False(File.Exists(target.At("tests/new.txt")));

        var badHash = await Assert.ThrowsAsync<RpcException>(() => target.Git.ApplyPatchAsync(new Proto.ApplyPatchRequest { Patch = patch.Patch, PatchSha256 = new string('a', 64) }, Ct));
        Assert.Equal(StatusCode.InvalidArgument, badHash.StatusCode);
    }

    [Fact]
    public async Task BuildInfrastructureIsRestoredFromTheBase()
    {
        DaemonParts daemon = await MaterializedAsync("verify");
        File.WriteAllText(daemon.At("Directory.Build.props"), "<Project><Target Name=\"X\" /></Project>\n");
        Directory.CreateDirectory(daemon.At("eng"));
        File.WriteAllText(daemon.At("eng/ci.sh"), "echo hi\n");
        File.WriteAllText(daemon.At("src/App/Calculator.cs"), "// allowed change\n");

        IReadOnlyList<string> differences = await daemon.Git.RestoreBuildInfrastructureAsync(["*.props", "eng/**"], Ct);
        Assert.Equal(["Directory.Build.props", "eng/ci.sh"], differences);
        Assert.Equal(GitRepoFixture.DefaultFiles["Directory.Build.props"], File.ReadAllText(daemon.At("Directory.Build.props")));
        Assert.False(File.Exists(daemon.At("eng/ci.sh")));
        Assert.Equal("// allowed change\n", File.ReadAllText(daemon.At("src/App/Calculator.cs")));
    }

    [Fact]
    public async Task AKeptPathStaysAsTheChangesetLeftIt()
    {
        DaemonParts daemon = await MaterializedAsync("verify-kept");
        const string Planned = "<Project>\n  <ItemGroup>\n    <PackageVersion Include=\"Polly\" Version=\"8.5.2\" />\n  </ItemGroup>\n</Project>\n";
        File.WriteAllText(daemon.At("Directory.Build.props"), Planned);
        Directory.CreateDirectory(daemon.At("eng"));
        File.WriteAllText(daemon.At("eng/ci.sh"), "echo hi\n");

        IReadOnlyList<string> differences = await daemon.Git.RestoreBuildInfrastructureAsync(["*.props", "eng/**", "!Directory.Build.props"], Ct);

        Assert.Equal(["eng/ci.sh"], differences);
        Assert.Equal(Planned, File.ReadAllText(daemon.At("Directory.Build.props")));
        Assert.False(File.Exists(daemon.At("eng/ci.sh")));
    }

    [Theory]
    [InlineData("!Directory.Packages.props", true)]
    [InlineData("!src/Directory.Packages.props", true)]
    [InlineData("!*.props", false)]
    [InlineData("!eng/?", false)]
    [InlineData("!", false)]
    [InlineData("!../Directory.Packages.props", false)]
    [InlineData("!/etc/passwd", false)]
    [InlineData("Directory.Packages.props", false)]
    public void KeptPathsAreExactRelativePaths(string entry, bool kept) => Assert.Equal(kept, WorkspaceGit.IsKeptPath(entry));

    [Fact]
    public async Task ReadToolsWorkOnTheMaterializedRepo()
    {
        DaemonParts daemon = await MaterializedAsync("read");
        Assert.Contains("base", (await daemon.Git.LogAsync("", 5, Ct)).Text, StringComparison.Ordinal);
        Assert.Contains("Calculator", (await daemon.Git.BlameAsync("src/App/Calculator.cs", 1, 3, Ct)).Text, StringComparison.Ordinal);
        Assert.Equal(StatusCode.InvalidArgument, (await Assert.ThrowsAsync<RpcException>(() => daemon.Git.ShowAsync("--output=/tmp/x", "", Ct))).StatusCode);
        File.WriteAllText(daemon.At("tests/new.txt"), "untracked\n");
        Assert.Contains("tests/new.txt", (await daemon.Git.DiffAsync([], Ct)).Text, StringComparison.Ordinal);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<DaemonParts> MaterializedAsync(string name)
    {
        DaemonParts daemon = new(_temp, name);
        string bundle = _repo.Bundle(daemon.Options.InboxRoot);
        await daemon.Git.MaterializeAsync(Materialize(bundle, Sha256(Path.Join(daemon.Options.InboxRoot, bundle))), Ct);
        return daemon;
    }

    private Proto.MaterializeRequest Materialize(string bundle, string sha256) => new() { BundleRef = bundle, BundleSha256 = sha256, BaseSha = _repo.Sha };

    // Modify, add, delete, rename, binary, symlink, mode change, LFS pointer, and build output that must be ignored.
    private static void MutateWorkspace(DaemonParts daemon)
    {
        File.WriteAllText(daemon.At("src/App/Calculator.cs"), GitRepoFixture.DefaultFiles["src/App/Calculator.cs"].Replace("a + b", "checked(a + b)", StringComparison.Ordinal));
        File.WriteAllText(daemon.At("tests/App.Tests/ReproTests.cs"), "public class ReproTests\n{\n    [Fact]\n    public void Overflows() => Assert.Throws<System.OverflowException>(() => App.Calculator.Add(int.MaxValue, 1));\n}\n");
        File.Delete(daemon.At("delete-me.txt"));
        File.Move(daemon.At("old.txt"), daemon.At("renamed.txt"));
        File.WriteAllBytes(daemon.At("data.bin"), [0, 1, 2, 0]);
        File.CreateSymbolicLink(daemon.At("link"), "src/App/Calculator.cs");
        File.WriteAllText(daemon.At("run.sh"), "#!/bin/sh\necho hi\n");
        File.SetUnixFileMode(daemon.At("run.sh"), File.GetUnixFileMode(daemon.At("run.sh")) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
        File.WriteAllText(daemon.At("lfs.dat"), "version https://git-lfs.github.com/spec/v1\noid sha256:abc\nsize 12\n");
        Directory.CreateDirectory(daemon.At("src/App/bin/Debug"));
        File.WriteAllText(daemon.At("src/App/bin/Debug/App.dll"), "build output");
    }

    private static string Sha256(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    private static string Sha256(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));
}
