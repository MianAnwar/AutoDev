namespace AutoDev.Governor;

/// <summary>Entry point of <c>autodev-governor</c>.</summary>
internal static class Program
{
    private static Task Main(string[] args) => GovernorApp.Build(args).RunAsync();
}
