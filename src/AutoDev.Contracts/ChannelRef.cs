using System.Diagnostics.CodeAnalysis;
using AutoDev.Contracts.Model;

namespace AutoDev.Contracts;

/// <summary>
/// A chat thread (spec Section 7.1): <c>slack:{team}/{channel}/{thread_ts}</c> or
/// <c>teams:{tenant}/{conversationId}/{activityId}</c>. The thread key is unique in <c>case_threads</c>.
/// </summary>
public sealed record ChannelRef(ChatPlatform Platform, string Workspace, string Channel, string Thread)
{
    /// <summary>The canonical thread key.</summary>
    public string ThreadKey() => $"{(Platform == ChatPlatform.Slack ? "slack" : "teams")}:{Workspace}/{Channel}/{Thread}";

    /// <summary>Parses a thread key. The middle segment may contain '/' (Teams conversation IDs).</summary>
    public static bool TryParse(string? threadKey, [NotNullWhen(true)] out ChannelRef? channel)
    {
        channel = null;
        if (threadKey is null) return false;
        int colon = threadKey.IndexOf(':');
        if (colon <= 0) return false;
        ChatPlatform? platform = threadKey[..colon] switch { "slack" => ChatPlatform.Slack, "teams" => ChatPlatform.Teams, _ => null };
        string rest = threadKey[(colon + 1)..];
        int first = rest.IndexOf('/');
        int last = rest.LastIndexOf('/');
        if (platform is null || first <= 0 || last <= first + 1 || last == rest.Length - 1) return false;
        channel = new ChannelRef(platform.Value, rest[..first], rest[(first + 1)..last], rest[(last + 1)..]);
        return true;
    }

    /// <summary>Parses a thread key or throws <see cref="FormatException"/>.</summary>
    public static ChannelRef Parse(string threadKey) =>
        TryParse(threadKey, out ChannelRef? channel) ? channel : throw new FormatException("Not a thread key");
}
