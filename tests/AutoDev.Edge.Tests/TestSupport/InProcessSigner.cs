using AutoDev.ApprovalSigner.Minting;
using AutoDev.Contracts.Security;
using AutoDev.Edge.Security.Signer;

namespace AutoDev.Edge.Tests.TestSupport;

/// <summary>The portal's signer client, calling the real minter in process instead of over HTTP; records portal requests.</summary>
public sealed class InProcessSigner(ActorTokenMinter minter) : IApprovalSignerClient
{
    public List<PortalMintRequest> PortalRequests { get; } = [];

    public Task<MintResponse> MintForChatAsync(ChatMintRequest request, CancellationToken cancellationToken = default) =>
        minter.MintForChatAsync(request, cancellationToken);

    public Task<MintResponse> MintForPortalAsync(PortalMintRequest request, CancellationToken cancellationToken = default)
    {
        PortalRequests.Add(request);
        return minter.MintForPortalAsync(request, cancellationToken);
    }

    public Task<TrustedKeys> GetActorKeysAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
}
