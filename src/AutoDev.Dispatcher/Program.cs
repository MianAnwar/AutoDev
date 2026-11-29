namespace AutoDev.Dispatcher;

/// <summary>Entry point of <c>autodev-dispatcher</c>.</summary>
internal static class Program
{
    private static Task Main(string[] args) => DispatcherApp.Build(args).RunAsync();
}
