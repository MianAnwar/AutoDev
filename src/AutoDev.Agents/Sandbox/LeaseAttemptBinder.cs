using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using Temporalio.Exceptions;

namespace AutoDev.Agents.Sandbox;

/// <summary>
/// The binder for real <c>sandboxd</c> pods (spec Section 5.4 Resume). A retried attempt calls the sandbox controller's
/// <c>POST /internal/sandboxes/reacquire</c> (<see cref="SandboxAttemptApi"/>) over mTLS with the agent runner's client
/// certificate. The controller rebuilds the pod from the base SHA plus the checkpoint's <c>agent.workspace_patch</c>,
/// binds it to the new attempt and deletes the older attempts' pods. It answers 409 <c>{"code"}</c> for a refusal and
/// 422 or 503 <c>{"errorType", "nonRetryable"}</c> when the rebuild failed; both keep their meaning here.
/// </summary>
public sealed class LeaseAttemptBinder(HttpClient controller) : ISandboxBinder, IDisposable
{
    private static readonly Uri Reacquire = new(SandboxAttemptApi.ReacquirePath, UriKind.Relative);

    /// <summary>A binder for <see cref="AgentOptions.SandboxControllerEndpoint"/>, with the mTLS client certificate.</summary>
    public static LeaseAttemptBinder Create(AgentOptions options) => new(new HttpClient(MtlsHandler.Create(options))
    {
        BaseAddress = new Uri(options.SandboxControllerEndpoint ?? throw new InvalidOperationException("AutoDev:Agents:SandboxControllerEndpoint is not set")),
    });

    /// <inheritdoc />
    public async Task<SandboxLease> BindAsync(SandboxReacquireRequest request, CancellationToken ct)
    {
        if (SandboxAttempts.IsBound(request)) return request.PreviousLease;
        SandboxAttempts.ThrowIfRefused(request.Refusal());

        using HttpResponseMessage response = await controller.PostAsJsonAsync(Reacquire, request, ct);
        if (response.IsSuccessStatusCode)
        {
            SandboxReacquireResponse reply = await response.Content.ReadFromJsonAsync<SandboxReacquireResponse>(ct)
                ?? throw new InvalidDataException("Empty re-acquire response");
            return SandboxAttempts.Verified(request, reply.Lease);
        }

        ControllerError? error = await ReadErrorAsync(response, ct);
        if (response.StatusCode == HttpStatusCode.Conflict) SandboxAttempts.ThrowIfRefused(error?.Code ?? SandboxAttemptApi.StaleAttempt);
        if (error?.ErrorType is { } errorType && ErrorTypes.All.Contains(errorType))
            throw new ApplicationFailureException($"The sandbox controller could not re-acquire ({(int)response.StatusCode})",
                errorType: errorType, nonRetryable: error.NonRetryable);
        // Other 4xx (caller identity refused, malformed request) will not heal on retry; 5xx and transport errors may.
        if ((int)response.StatusCode is >= 400 and < 500)
            throw new ApplicationFailureException($"The sandbox controller refused the re-acquire ({(int)response.StatusCode})",
                errorType: ErrorTypes.BadRequest, nonRetryable: true);
        throw new HttpRequestException($"The sandbox controller answered {(int)response.StatusCode}", null, response.StatusCode);
    }

    /// <inheritdoc />
    public void Dispose() => controller.Dispose();

    private static async Task<ControllerError?> ReadErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            return response.Content.Headers.ContentLength == 0 ? null : await response.Content.ReadFromJsonAsync<ControllerError>(ct);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record ControllerError(string? Code, string? ErrorType, bool NonRetryable);
}
