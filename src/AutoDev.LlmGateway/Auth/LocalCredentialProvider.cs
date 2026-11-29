using Microsoft.Extensions.Options;

namespace AutoDev.LlmGateway.Auth;

/// <summary>Local mode: a developer key from user-secrets or the environment (never appsettings); none when unset.</summary>
public sealed class LocalCredentialProvider(IOptions<GatewayOptions> options) : ICredentialProvider
{
    /// <inheritdoc />
    public ValueTask<(string Header, string Value)?> GetAsync(string workspace, CancellationToken ct) =>
        ValueTask.FromResult<(string, string)?>(string.IsNullOrEmpty(options.Value.LocalApiKey) ? null : ("x-api-key", options.Value.LocalApiKey));
}
