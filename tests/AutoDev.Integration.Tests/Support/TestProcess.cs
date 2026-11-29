using System.Runtime.CompilerServices;

namespace AutoDev.Integration.Tests.Support;

/// <summary>Process-wide settings of this test run, applied before any host is built.</summary>
internal static class TestProcess
{
    /// <summary>
    /// Every host this suite builds (the workers, the edge services, each in-process <c>sandboxd</c> and the smoke tests' hosts)
    /// would otherwise watch its appsettings files for changes, one inotify instance each. Linux caps those per user (128 by
    /// default, shared with the IDE), so a run with many hosts fails with "The configured user limit (128) on the number of
    /// inotify instances has been reached". Nothing here reloads configuration, so the hosts read it once.
    /// </summary>
    [ModuleInitializer]
    internal static void ReadConfigurationOnce() => Environment.SetEnvironmentVariable("DOTNET_hostBuilder__reloadConfigOnChange", "false");
}
