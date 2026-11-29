using AutoDev.Edge.Security.Inbox;
using AutoDev.Edge.Security.Signer;
using Microsoft.Extensions.Options;

namespace AutoDev.Ingress;

/// <summary>
/// The steps every ingress endpoint shares after its own signature check: idempotency, the signer call for clicks,
/// persistence (raw body to <c>restricted</c>, metadata row to the inbox) and outcome accounting (spec Sections 3.1 and 3.3).
/// </summary>
public sealed class IngressPipeline(InboxWriter writer, IApprovalSignerClient signer, IOptions<IngressOptions> options, ILogger<IngressPipeline> logger)
{
    /// <summary>The tenant of this deployment.</summary>
    public string Tenant => options.Value.Tenant;

    /// <summary>The ingress settings.</summary>
    public IngressOptions Options => options.Value;

    /// <summary>Logs and counts a rejected request; answers <paramref name="status"/>.</summary>
    public IResult Reject(string source, string reason, int status)
    {
        IngressLog.Rejected(logger, source, reason);
        IngressLog.Count(source, "rejected");
        return Results.StatusCode(status);
    }

    /// <summary>Logs and counts a verified event that AutoDev ignores; answers 200 (or <paramref name="ack"/>) so the sender does not retry.</summary>
    public IResult Drop(string source, string reason, IResult? ack = null)
    {
        IngressLog.Dropped(logger, source, reason);
        IngressLog.Count(source, "dropped");
        return ack ?? Results.Ok();
    }

    /// <summary>True when the key was already persisted (a retry or redelivery); counts it.</summary>
    public async Task<bool> IsDuplicateAsync(string source, string key, CancellationToken cancellationToken)
    {
        if (!await writer.ExistsAsync(key, cancellationToken).ConfigureAwait(false)) return false;
        IngressLog.Duplicate(logger, source);
        IngressLog.Count(source, "duplicate");
        return true;
    }

    /// <summary>Persists a verified request and answers <paramref name="ack"/>, also for a duplicate.</summary>
    public async Task<IResult> PersistAsync(InboxSubmission submission, IResult ack, CancellationToken cancellationToken)
    {
        InboxWrite write = await writer.WriteAsync(submission, cancellationToken).ConfigureAwait(false);
        if (write.Status == InboxWriteStatus.Duplicate)
        {
            IngressLog.Duplicate(logger, submission.Source);
            IngressLog.Count(submission.Source, "duplicate");
        }
        else
        {
            IngressLog.Acked(logger, submission.Source);
            IngressLog.Count(submission.Source, "persisted");
        }
        return ack;
    }

    /// <summary>
    /// Forwards a raw signed click to the approval signer within the client's budget. A failure or timeout becomes the
    /// <see cref="MintRejections.SignerUnavailable"/> rejection: the click is still persisted, without a token.
    /// </summary>
    public async Task<MintResponse> MintAsync(ChatMintRequest request, string source, CancellationToken cancellationToken)
    {
        MintResponse response;
        try
        {
            response = await signer.MintForChatAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            response = MintResponse.Rejected(MintRejections.SignerUnavailable);
        }
        if (response.Token is null) IngressLog.SignerRefused(logger, source, response.Rejection ?? MintRejections.SignerUnavailable);
        return response;
    }
}
