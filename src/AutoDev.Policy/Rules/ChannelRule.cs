using AutoDev.Contracts;
using AutoDev.Contracts.Model;

namespace AutoDev.Policy.Rules;

/// <summary>A channel named in policy (AppSec intake, <c>#autodev-shadow</c>).</summary>
public sealed class ChannelRule
{
    public ChatPlatform Platform { get; set; }

    public string Workspace { get; set; } = "";

    public string Channel { get; set; } = "";

    /// <summary>The channel as a thread-less <see cref="ChannelRef"/>.</summary>
    public ChannelRef ToChannelRef() => new(Platform, Workspace, Channel, "");
}
