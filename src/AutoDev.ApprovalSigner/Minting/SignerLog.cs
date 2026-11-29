using System.Diagnostics.Metrics;
using AutoDev.Contracts.Security;
using AutoDev.Edge.Security;
using AutoDev.Observability;
using Microsoft.Extensions.Logging;

namespace AutoDev.ApprovalSigner.Minting;

/// <summary>Signer logs and metrics: source, action, reason and actor hash only.</summary>
internal static partial class SignerLog
{
    /// <summary><c>autodev.signer.mints{source, outcome}</c>.</summary>
    public static readonly Counter<long> Mints = AutoDevTelemetry.Meter.CreateCounter<long>("autodev.signer.mints", "{token}", "Actor tokens minted or refused");

    [LoggerMessage(EventId = EdgeLogEvents.TokenMinted, EventName = "signer.minted", Level = LogLevel.Information,
        Message = "Minted an actor token for {Action} from {Source} (actor {ActorIdHash})")]
    public static partial void TokenMinted(ILogger logger, string action, IdentitySource source, string actorIdHash);

    [LoggerMessage(EventId = EdgeLogEvents.MintRejected, EventName = "signer.rejected", Level = LogLevel.Warning,
        Message = "Refused an actor token request from {Source}: {Reason}")]
    public static partial void MintRejected(ILogger logger, IdentitySource source, string reason);

    [LoggerMessage(EventId = EdgeLogEvents.RejectionBurst, EventName = "signer.rejection_burst", Level = LogLevel.Error,
        Message = "Approver rejection burst: {Count} rejections in the window for actor {ActorIdHash} (P2)")]
    public static partial void RejectionBurst(ILogger logger, int count, string actorIdHash);
}
