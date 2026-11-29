namespace AutoDev.LlmGateway.Auth;

/// <summary>The credential the gateway injects for a workspace (spec Section 9.1). Workers and sandboxes hold none.</summary>
public interface ICredentialProvider
{
    /// <summary>The header name and value to send upstream, or null to send none.</summary>
    ValueTask<(string Header, string Value)?> GetAsync(string workspace, CancellationToken ct);
}
