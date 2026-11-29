namespace AutoDev.LlmGateway.Proxy;

/// <summary>HttpContext item keys set by admission and read by the transforms.</summary>
public static class GatewayItems
{
    public const string Workspace = "autodev.workspace";
    public const string Lane = "autodev.lane";
}
