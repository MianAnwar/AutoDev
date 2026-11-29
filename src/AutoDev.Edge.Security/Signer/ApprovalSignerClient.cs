using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Azure.Core;
using AutoDev.Contracts.Security;

namespace AutoDev.Edge.Security.Signer;

/// <summary>Settings of callers of <c>autodev-approval-signer</c> (<c>AutoDev:ApprovalSigner:Client</c>).</summary>
public sealed class SignerClientOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:ApprovalSigner:Client";

    /// <summary>The signer's internal base URL.</summary>
    public Uri? BaseUrl { get; set; }

    /// <summary>
    /// Production: the signer's Entra application ID URI; callers present a managed-identity token for it.
    /// TODO(spec §3.2): the mTLS alternative (service mesh identity) is not set up; managed-identity tokens are the only path built.
    /// </summary>
    public string? Audience { get; set; }

    /// <summary>The per-call budget; ingress must still acknowledge Slack within 3 s.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMilliseconds(1500);
}

/// <summary>The approval signer's API, as seen by ingress and the portal (the only identities allowed to call it).</summary>
public interface IApprovalSignerClient
{
    /// <summary>Forwards a raw signed Slack or Teams click.</summary>
    Task<MintResponse> MintForChatAsync(ChatMintRequest request, CancellationToken cancellationToken = default);

    /// <summary>Forwards a portal ID token and the requested action.</summary>
    Task<MintResponse> MintForPortalAsync(PortalMintRequest request, CancellationToken cancellationToken = default);

    /// <summary>Local mode: the signer's public actor-token keys.</summary>
    Task<TrustedKeys> GetActorKeysAsync(CancellationToken cancellationToken = default);
}

/// <summary>HTTP client of the signer. A non-success answer that is not a rejection maps to <see cref="MintRejections.SignerUnavailable"/>.</summary>
public sealed class HttpApprovalSignerClient(HttpClient http, SignerClientOptions options, TokenCredential? credential) : IApprovalSignerClient
{
    /// <inheritdoc />
    public Task<MintResponse> MintForChatAsync(ChatMintRequest request, CancellationToken cancellationToken = default) =>
        PostAsync("v1/actor-tokens/chat", request, cancellationToken);

    /// <inheritdoc />
    public Task<MintResponse> MintForPortalAsync(PortalMintRequest request, CancellationToken cancellationToken = default) =>
        PostAsync("v1/actor-tokens/portal", request, cancellationToken);

    /// <inheritdoc />
    public async Task<TrustedKeys> GetActorKeysAsync(CancellationToken cancellationToken = default)
    {
        using HttpRequestMessage message = await CreateAsync(HttpMethod.Get, "v1/keys", cancellationToken).ConfigureAwait(false);
        using HttpResponseMessage response = await http.SendAsync(message, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<TrustedKeys>(cancellationToken).ConfigureAwait(false) ?? TrustedKeys.Empty;
    }

    private async Task<MintResponse> PostAsync<T>(string path, T body, CancellationToken cancellationToken)
    {
        using HttpRequestMessage message = await CreateAsync(HttpMethod.Post, path, cancellationToken).ConfigureAwait(false);
        message.Content = JsonContent.Create(body);
        using HttpResponseMessage response = await http.SendAsync(message, cancellationToken).ConfigureAwait(false);
        if (response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.Forbidden)
        {
            MintResponse? mint = await response.Content.ReadFromJsonAsync<MintResponse>(cancellationToken).ConfigureAwait(false);
            if (mint is not null) return mint;
        }
        return MintResponse.Rejected(MintRejections.SignerUnavailable);
    }

    private async Task<HttpRequestMessage> CreateAsync(HttpMethod method, string path, CancellationToken cancellationToken)
    {
        var message = new HttpRequestMessage(method, path);
        if (credential is not null)
        {
            if (string.IsNullOrEmpty(options.Audience)) throw new InvalidOperationException("AutoDev:ApprovalSigner:Client:Audience is required");
            AccessToken token = await credential.GetTokenAsync(new TokenRequestContext([options.Audience.TrimEnd('/') + "/.default"]), cancellationToken)
                .ConfigureAwait(false);
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        }
        return message;
    }
}
