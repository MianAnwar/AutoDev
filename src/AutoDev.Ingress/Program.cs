namespace AutoDev.Ingress;

/// <summary>Entry point of <c>autodev-ingress</c>.</summary>
internal static class Program
{
    private static Task Main(string[] args) => IngressApp.Build(args).RunAsync();
}
