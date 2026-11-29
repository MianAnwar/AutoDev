extern alias sandboxd;

using AutoDev.Sandbox.Tests.Support;
using Grpc.Core;
using sandboxd::AutoDev.Sandbox.Daemon.Workspace;

namespace AutoDev.Sandbox.Tests.Daemon;

/// <summary>Path confinement (spec Sections 3.2 Z4 and 9.1): traversal, absolute paths, .git, symlink escapes, special files.</summary>
public sealed class PathGuardTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly DaemonParts _daemon;

    public PathGuardTests()
    {
        _daemon = new DaemonParts(_temp);
        Directory.CreateDirectory(_daemon.At("src"));
        Directory.CreateDirectory(_daemon.At("tests"));
        Directory.CreateDirectory(_daemon.At(".git"));
        File.WriteAllText(_daemon.At("src/a.cs"), "class A {}\n");
        File.WriteAllText(_daemon.At(".git/config"), "[core]\n");
        File.WriteAllText(Path.Join(_temp.Path, "outside.txt"), "secret\n");
    }

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("src/../../outside.txt")]
    [InlineData("src/..")]
    [InlineData("/etc/passwd")]
    [InlineData("~/x")]
    [InlineData("C:/x")]
    [InlineData("src\\a.cs")]
    [InlineData(".git/config")]
    [InlineData("src/.GIT/config")]
    [InlineData("src/a\u0000.cs")]
    public void TraversalAbsoluteAndGitPathsAreDenied(string path)
    {
        var error = Assert.Throws<RpcException>(() => _daemon.Guard.ResolveForRead(path));
        Assert.Equal(StatusCode.PermissionDenied, error.StatusCode);
    }

    [Fact]
    public void NormalizesDotSegmentsAndDuplicateSlashes()
    {
        Assert.Equal("src/a.cs", PathGuard.Normalize("./src//./a.cs"));
        Assert.Equal("", PathGuard.Normalize("."));
    }

    [Fact]
    public void AbsoluteSymlinkOutsideTheWorkspaceIsDenied()
    {
        File.CreateSymbolicLink(_daemon.At("src/escape"), Path.Join(_temp.Path, "outside.txt"));
        var error = Assert.Throws<RpcException>(() => _daemon.Guard.ResolveForRead("src/escape"));
        Assert.Equal(StatusCode.PermissionDenied, error.StatusCode);
    }

    [Fact]
    public void RelativeSymlinkClimbingOutIsDenied()
    {
        File.CreateSymbolicLink(_daemon.At("src/up"), "../../outside.txt");
        Assert.Equal(StatusCode.PermissionDenied, Assert.Throws<RpcException>(() => _daemon.Guard.ResolveForRead("src/up")).StatusCode);
    }

    [Fact]
    public void SymlinkedDirectoryOutsideIsDeniedForReadsBelowIt()
    {
        Directory.CreateSymbolicLink(_daemon.At("etc"), "/etc");
        Assert.Equal(StatusCode.PermissionDenied, Assert.Throws<RpcException>(() => _daemon.Guard.ResolveForRead("etc/passwd")).StatusCode);
    }

    [Fact]
    public void SymlinkIntoGitIsDenied()
    {
        File.CreateSymbolicLink(_daemon.At("src/cfg"), "../.git/config");
        Assert.Equal(StatusCode.PermissionDenied, Assert.Throws<RpcException>(() => _daemon.Guard.ResolveForRead("src/cfg")).StatusCode);
    }

    [Fact]
    public void InternalSymlinkResolvesToItsRealPath()
    {
        File.CreateSymbolicLink(_daemon.At("tests/link.cs"), "../src/a.cs");
        ResolvedPath resolved = _daemon.Guard.ResolveForRead("tests/link.cs");
        Assert.Equal("src/a.cs", resolved.RelativePath);
        Assert.Equal(EntryType.Regular, resolved.Type);
    }

    [Fact]
    public void WritingThroughASymlinkIsDenied()
    {
        File.CreateSymbolicLink(_daemon.At("tests/link.cs"), "../src/a.cs");
        Assert.Equal(StatusCode.PermissionDenied, Assert.Throws<RpcException>(() => _daemon.Guard.ResolveForWrite("tests/link.cs")).StatusCode);
    }

    [Fact]
    public void FifoAndDeviceFilesAreDenied()
    {
        Cli.Run(_daemon.Options.WorkspaceRoot, "mkfifo", "src/pipe");
        File.CreateSymbolicLink(_daemon.At("src/null"), "/dev/null");
        Assert.Equal(EntryType.Special, FileTypeProbe.Probe(_daemon.At("src/pipe")));
        Assert.Equal(EntryType.Special, FileTypeProbe.Probe("/dev/null"));
        Assert.Equal(StatusCode.PermissionDenied, Assert.Throws<RpcException>(() => _daemon.Guard.ResolveForRead("src/pipe")).StatusCode);
        Assert.Equal(StatusCode.PermissionDenied, Assert.Throws<RpcException>(() => _daemon.Guard.ResolveForRead("src/null")).StatusCode);
    }

    [Fact]
    public void WriteResolvesMissingParentsInsideTheWorkspace()
    {
        ResolvedPath target = _daemon.Guard.ResolveForWrite("tests/New/Deep/ReproTests.cs");
        Assert.Equal(EntryType.Missing, target.Type);
        Assert.Equal("tests/New/Deep/ReproTests.cs", target.RelativePath);
    }
}
