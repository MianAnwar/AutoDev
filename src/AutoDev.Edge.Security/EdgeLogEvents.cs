using AutoDev.Observability;

namespace AutoDev.Edge.Security;

/// <summary>
/// G4 log event IDs inside the Edge range (7000 to 7999) of <see cref="LogEvents"/>; the shared ones (7000 to 7002) stay in
/// AutoDev.Observability. Structured fields only: never message text, tokens or raw object IDs.
/// </summary>
public static class EdgeLogEvents
{
    // 7100s: approval signer
    public const int TokenMinted = 7100;
    public const int MintRejected = 7101;
    public const int RejectionBurst = 7102;

    // 7200s: ingress
    public const int IngressDuplicate = 7200;
    public const int IngressDropped = 7201;
    public const int SignerCallFailed = 7202;
    public const int ModalOpenFailed = 7203;

    // 7300s: dispatcher
    public const int RowDispatched = 7300;
    public const int RowDropped = 7301;
    public const int RowFailed = 7302;
    public const int RowParked = 7303;
    public const int RelayBackoff = 7304;
    public const int OutboxPublished = 7305;

    // 7400s: Governor
    public const int CheckPosted = 7400;
    public const int CheckFailed = 7401;

    // 7500s: portal
    public const int PortalActionAccepted = 7500;
    public const int PortalPurgeFailed = 7501;
}
