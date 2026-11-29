using AutoDev.Contracts.Activities;

namespace AutoDev.Agents.Sandbox;

/// <summary>Opens the <c>sandboxd</c> connection of a leased sandbox.</summary>
public interface ISandboxGatewayFactory
{
    /// <summary>The gateway for <paramref name="lease"/>.</summary>
    ISandboxGateway For(SandboxLease lease);
}
