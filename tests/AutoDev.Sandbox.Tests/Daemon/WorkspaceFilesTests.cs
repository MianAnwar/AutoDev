extern alias sandboxd;

using System.Text;
using AutoDev.Sandbox.Tests.Support;
using Grpc.Core;
using sandboxd::AutoDev.Sandbox.Daemon.Workspace;
using Proto = sandboxd::AutoDev.Sandbox.Protocol;

namespace AutoDev.Sandbox.Tests.Daemon;

/// <summary><c>read_file</c> limits, <c>write_test_file</c> globs and text-editor semantics with the stale-edit check (spec Section 5.3).</summary>
public sealed class WorkspaceFilesTests : IDisposable
{
    private static readonly string[] TestsOnly = ["tests/**"];
    private static readonly string[] Everything = ["**"];
    private readonly TempDirectory _temp = new();
    private readonly DaemonParts _daemon;

    public WorkspaceFilesTests()
    {
        _daemon = new DaemonParts(_temp);
        Directory.CreateDirectory(_daemon.At("src"));
        Directory.CreateDirectory(_daemon.At("tests"));
        File.WriteAllText(_daemon.At("src/big.txt"), string.Join('\n', Enumerable.Range(1, 1000).Select(i => $"line {i}")) + "\n");
        File.WriteAllText(_daemon.At("src/a.cs"), "class A\n{\n    int x = 1;\n    int y = 1;\n}\n");
    }

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void ReadsAreCappedAt400Lines()
    {
        Proto.ReadFileReply reply = _daemon.Files.ReadFile(new Proto.ReadFileRequest { Path = "src/big.txt", StartLine = 10, EndLine = 900 });
        Assert.Equal(10, reply.StartLine);
        Assert.Equal(409, reply.EndLine);
        Assert.Equal(1000, reply.TotalLines);
        Assert.Equal(400, reply.Content.Split('\n').Length);
        Assert.Equal(TextFile.Sha256(File.ReadAllBytes(_daemon.At("src/big.txt"))), reply.FileSha256);
    }

    [Fact]
    public void ReadBeyondTheEndIsInvalid() =>
        Assert.Equal(StatusCode.InvalidArgument, Assert.Throws<RpcException>(() => _daemon.Files.ReadFile(new Proto.ReadFileRequest { Path = "src/a.cs", StartLine = 50 })).StatusCode);

    [Fact]
    public void WriteOutsideTheWritableGlobsIsDenied()
    {
        var error = Assert.Throws<RpcException>(() => _daemon.Files.WriteFile(new Proto.WriteFileRequest { Path = "src/evil.cs", Content = "x" }, TestsOnly));
        Assert.Equal(StatusCode.PermissionDenied, error.StatusCode);
        Proto.WriteFileReply ok = _daemon.Files.WriteFile(new Proto.WriteFileRequest { Path = "tests/Repro/ReproTests.cs", Content = "class R {}" }, TestsOnly);
        Assert.Equal(TextFile.Sha256(Encoding.UTF8.GetBytes("class R {}")), ok.FileSha256);
    }

    [Fact]
    public void SymlinkInsideTheOverlayCannotWidenIt()
    {
        Directory.CreateSymbolicLink(_daemon.At("tests/src-link"), "../src");
        var error = Assert.Throws<RpcException>(() => _daemon.Files.WriteFile(new Proto.WriteFileRequest { Path = "tests/src-link/evil.cs", Content = "x" }, TestsOnly));
        Assert.Equal(StatusCode.PermissionDenied, error.StatusCode);
        Assert.False(File.Exists(_daemon.At("src/evil.cs")));
    }

    [Fact]
    public void StaleEditIsRejectedAndChangesNothing()
    {
        string before = File.ReadAllText(_daemon.At("src/a.cs"));
        Proto.EditReply reply = _daemon.Files.Edit(new Proto.EditRequest
        {
            Command = Proto.EditCommand.StrReplace, Path = "src/a.cs", OldStr = "int x = 1;", NewStr = "int x = 2;",
            ExpectedFileSha256 = new string('0', 64),
        }, Everything);
        Assert.True(reply.Stale);
        Assert.Equal(TextFile.Sha256(Encoding.UTF8.GetBytes(before)), reply.FileSha256);
        Assert.Equal(before, File.ReadAllText(_daemon.At("src/a.cs")));
    }

    [Fact]
    public void StrReplaceWithTheCurrentHashApplies()
    {
        string sha = TextFile.Sha256(File.ReadAllBytes(_daemon.At("src/a.cs")));
        Proto.EditReply reply = _daemon.Files.Edit(new Proto.EditRequest
        {
            Command = Proto.EditCommand.StrReplace, Path = "src/a.cs", OldStr = "int x = 1;", NewStr = "int x = 2;", ExpectedFileSha256 = sha,
        }, Everything);
        Assert.False(reply.Stale);
        Assert.Contains("int x = 2;", File.ReadAllText(_daemon.At("src/a.cs")));
        Assert.Equal(TextFile.Sha256(File.ReadAllBytes(_daemon.At("src/a.cs"))), reply.FileSha256);
    }

    [Fact]
    public void StrReplaceMustMatchExactlyOnce()
    {
        var multiple = Assert.Throws<RpcException>(() => _daemon.Files.Edit(new Proto.EditRequest { Command = Proto.EditCommand.StrReplace, Path = "src/a.cs", OldStr = " = 1;", NewStr = " = 2;" }, Everything));
        Assert.Equal(StatusCode.InvalidArgument, multiple.StatusCode);
        var missing = Assert.Throws<RpcException>(() => _daemon.Files.Edit(new Proto.EditRequest { Command = Proto.EditCommand.StrReplace, Path = "src/a.cs", OldStr = "nope", NewStr = "x" }, Everything));
        Assert.Equal(StatusCode.InvalidArgument, missing.StatusCode);
    }

    [Fact]
    public void InsertAndCreate()
    {
        _daemon.Files.Edit(new Proto.EditRequest { Command = Proto.EditCommand.Insert, Path = "src/a.cs", InsertLine = 2, NewStr = "    // inserted" }, Everything);
        Assert.Equal("class A\n{\n    // inserted\n    int x = 1;\n    int y = 1;\n}\n", File.ReadAllText(_daemon.At("src/a.cs")));

        _daemon.Files.Edit(new Proto.EditRequest { Command = Proto.EditCommand.Create, Path = "src/New/B.cs", FileText = "class B {}\n" }, Everything);
        Assert.Equal("class B {}\n", File.ReadAllText(_daemon.At("src/New/B.cs")));
        Assert.Equal(StatusCode.InvalidArgument,
            Assert.Throws<RpcException>(() => _daemon.Files.Edit(new Proto.EditRequest { Command = Proto.EditCommand.Create, Path = "src/New/B.cs", FileText = "x" }, Everything)).StatusCode);
    }

    [Fact]
    public void ViewNumbersLines()
    {
        Proto.EditReply reply = _daemon.Files.Edit(new Proto.EditRequest { Command = Proto.EditCommand.View, Path = "src/a.cs", ViewStartLine = 3, ViewEndLine = 3 }, []);
        Assert.Equal("     3\t    int x = 1;", reply.Output);
    }
}
