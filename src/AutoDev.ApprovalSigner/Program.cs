namespace AutoDev.ApprovalSigner;

/// <summary>Entry point of <c>autodev-approval-signer</c>.</summary>
internal static class Program
{
    private static Task Main(string[] args) => ApprovalSignerApp.Build(args).RunAsync();
}
