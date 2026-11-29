using System.Runtime.InteropServices;

namespace AutoDev.Sandbox.Daemon.Workspace;

/// <summary>The type of a directory entry, without following a final symlink.</summary>
public enum EntryType
{
    Missing,
    Regular,
    Directory,
    Symlink,
    /// <summary>FIFO, socket, character or block device: never read or written (a FIFO would block the server).</summary>
    Special,
}

/// <summary>
/// <c>lstat</c> for <see cref="PathGuard"/>. .NET reports FIFOs and devices as ordinary files, so this calls the
/// runtime's own PAL export, whose struct layout is the same on every architecture.
/// </summary>
public static class FileTypeProbe
{
    private const int TypeMask = 0xF000;
    private const int DirectoryType = 0x4000;
    private const int RegularType = 0x8000;
    private const int SymlinkType = 0xA000;

    /// <summary>The entry type of <paramref name="path"/>.</summary>
    public static EntryType Probe(string path)
    {
        if (LStat(path, out PalFileStatus status) != 0) return EntryType.Missing;
        return (status.Mode & TypeMask) switch
        {
            RegularType => EntryType.Regular,
            DirectoryType => EntryType.Directory,
            SymlinkType => EntryType.Symlink,
            _ => EntryType.Special, // FIFO, socket, character or block device
        };
    }

    // The first two fields of the runtime's FileStatus; Size leaves room for the rest of the struct.
    [StructLayout(LayoutKind.Sequential, Size = 256)]
    private struct PalFileStatus
    {
        public int Flags;
        public int Mode;
    }

    // VERIFY(spec §9.1): SystemNative_LStat is the runtime's internal PAL export (stable since .NET Core 2); the FIFO and
    // device tests in AutoDev.Sandbox.Tests fail if a runtime upgrade changes it.
    [DllImport("libSystem.Native", EntryPoint = "SystemNative_LStat")]
    private static extern int LStat([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out PalFileStatus status);
}
