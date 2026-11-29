namespace AutoDev.Portal;

/// <summary>Entry point of <c>autodev-portal</c>.</summary>
internal static class Program
{
    private static Task Main(string[] args) => PortalApp.Build(args).RunAsync();
}
