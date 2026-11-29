namespace AutoDev.Sandbox.Tests.Support;

/// <summary>A temp folder deleted when the test ends.</summary>
public sealed class TempDirectory : IDisposable
{
    /// <summary>Creates the folder.</summary>
    public TempDirectory() => Path = Directory.CreateTempSubdirectory("autodev-sandbox-tests-").FullName;

    /// <summary>The absolute path.</summary>
    public string Path { get; }

    /// <summary>A path inside the folder, created as a directory.</summary>
    public string Sub(string name) => Directory.CreateDirectory(System.IO.Path.Join(Path, name)).FullName;

    /// <inheritdoc />
    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // Best effort: a process killed by a test may still be releasing a file.
        }
    }
}
