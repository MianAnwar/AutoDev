using System.Text.Json;
using AutoDev.Edge.Security.Verification;
using AutoDev.Observability;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoDev.Portal.Security;

/// <summary>
/// The portal's Entra OIDC sign-in rules (spec Sections 3.1, 8.4 and 8.5):
/// <list type="bullet">
/// <item>guest accounts are rejected at sign-in, so they never get a portal session (review finding SEC-6);</item>
/// <item>a step-up challenge asks Entra for the authentication context the gate requires, not a fixed one (review finding SEC-7).</item>
/// </list>
/// </summary>
public static partial class PortalSignIn
{
    /// <summary>The authentication property that asks for a step-up sign-in.</summary>
    public const string StepUpItem = "stepup";

    /// <summary>The authentication property naming the Conditional Access authentication context the step-up must satisfy.</summary>
    public const string StepUpContextItem = "stepup.acrs";

    /// <summary>The <c>OnTokenValidated</c> event: fails the sign-in of a guest account.</summary>
    public static Task OnTokenValidated(TokenValidatedContext context)
    {
        if (context.Principal is { } principal && GuestAccounts.IsGuest(principal.Claims))
        {
            ILogger logger = context.HttpContext.RequestServices?.GetService<ILoggerFactory>()?.CreateLogger(typeof(PortalSignIn).FullName!)
                ?? NullLogger.Instance;
            GuestRejected(logger);
            context.Fail("Guest accounts cannot sign in to the AutoDev portal.");
        }
        return Task.CompletedTask;
    }

    /// <summary>
    /// The <c>OnRedirectToIdentityProvider</c> event: for a step-up challenge, a fresh MFA sign-in (<c>max_age=0</c>) that
    /// satisfies the challenge's authentication context, or <paramref name="defaultAuthContext"/> when it names none.
    /// </summary>
    public static Task OnRedirectToIdentityProvider(RedirectContext context, string defaultAuthContext)
    {
        if (context.Properties.Items.TryGetValue(StepUpItem, out string? stepUp) && stepUp == "1")
        {
            string authContext = context.Properties.Items.TryGetValue(StepUpContextItem, out string? required) && !string.IsNullOrWhiteSpace(required)
                ? required
                : defaultAuthContext;
            // VERIFY(spec §8.5): Entra honours the acrs claims request and max_age=0 for a fresh MFA sign-in.
            context.ProtocolMessage.SetParameter("claims", StepUpClaims(authContext));
            context.ProtocolMessage.SetParameter("max_age", "0");
        }
        return Task.CompletedTask;
    }

    /// <summary>The authentication properties of a step-up challenge that returns to <paramref name="redirectUri"/>.</summary>
    public static AuthenticationProperties StepUpChallenge(string redirectUri, string? authContext)
    {
        var properties = new AuthenticationProperties { RedirectUri = redirectUri };
        properties.Items[StepUpItem] = "1";
        if (!string.IsNullOrWhiteSpace(authContext)) properties.Items[StepUpContextItem] = authContext;
        return properties;
    }

    /// <summary>The OIDC <c>claims</c> request parameter that makes <c>acrs</c> essential with <paramref name="authContext"/>.</summary>
    public static string StepUpClaims(string authContext) =>
        JsonSerializer.Serialize(new { id_token = new { acrs = new { essential = true, value = authContext } } });

    [LoggerMessage(EventId = LogEvents.Edge.GuestSignInRejected, EventName = LogEventNames.PortalGuestRejected, Level = LogLevel.Warning,
        Message = "Portal refused a guest account at sign-in")]
    private static partial void GuestRejected(ILogger logger);
}
