using System.Security.Claims;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Model;
using AutoDev.Edge.Security.Verification;
using AutoDev.Portal;
using AutoDev.Portal.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace AutoDev.Edge.Tests.Portal;

/// <summary>
/// The portal's Production sign-in as configured by <see cref="PortalApp.AddAutoDevPortal"/> (spec Section 8.5): guest accounts
/// are refused at sign-in (review finding SEC-6), and a step-up challenge asks Entra for the gate's authentication context
/// (SEC-7). Also the <see cref="CaseAccess"/> rule for security-sensitive cases.
/// </summary>
public sealed class PortalSignInTests : IDisposable
{
    private const string MemberOid = "0b1c2d3e-0000-4000-8000-0000000000e1";
    private readonly ServiceProvider _services;
    private readonly OpenIdConnectOptions _oidc;
    private readonly AuthenticationScheme _scheme = new(OpenIdConnectDefaults.AuthenticationScheme, null, typeof(OpenIdConnectHandler));

    public PortalSignInTests()
    {
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AutoDev:Mode"] = "Production",
            ["AutoDev:Portal:Tenant"] = "ssi-core",
            ["AutoDev:Portal:Oidc:Authority"] = "https://login.microsoftonline.com/00000000-0000-0000-0000-0000000000aa/v2.0",
            ["AutoDev:Portal:Oidc:ClientId"] = "autodev-portal-test",
            ["AutoDev:Portal:KillSwitchKey:KeyId"] = "kill-switch-test",
            ["AutoDev:Portal:KillSwitchKey:KeyUri"] = "https://example.vault.azure.net/keys/kill-switch/0000",
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(config);
        services.AddAutoDevPortal(config);
        _services = services.BuildServiceProvider();
        _oidc = _services.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>().Get(OpenIdConnectDefaults.AuthenticationScheme);
    }

    [Theory]
    [InlineData(GuestAccounts.AccountTypeClaim, "1")]
    [InlineData(GuestAccounts.UserTypeClaim, "Guest")]
    [InlineData("upn", "someone_partner.example#EXT#@ssi.onmicrosoft.com")]
    [InlineData("preferred_username", "someone_partner.example#ext#@ssi.onmicrosoft.com")]
    public async Task A_guest_account_is_refused_at_sign_in(string claim, string value)
    {
        TokenValidatedContext context = Validated(new Claim(claim, value));

        await _oidc.Events.TokenValidated(context);

        Assert.NotNull(context.Result?.Failure);
    }

    [Theory]
    [InlineData(GuestAccounts.AccountTypeClaim, "0")]
    [InlineData(GuestAccounts.UserTypeClaim, "Member")]
    [InlineData("upn", "someone@ssi.example")]
    public async Task A_member_account_signs_in(string claim, string value)
    {
        TokenValidatedContext context = Validated(new Claim(claim, value));

        await _oidc.Events.TokenValidated(context);

        Assert.Null(context.Result);
    }

    [Fact]
    public async Task A_step_up_challenge_asks_entra_for_the_gates_auth_context()
    {
        var context = new RedirectContext(new DefaultHttpContext { RequestServices = _services }, _scheme, _oidc,
            PortalSignIn.StepUpChallenge("/cases/AD-2026-000042/gates/1", "c2")) { ProtocolMessage = new OpenIdConnectMessage() };

        await _oidc.Events.RedirectToIdentityProvider(context);

        Assert.Equal("""{"id_token":{"acrs":{"essential":true,"value":"c2"}}}""", context.ProtocolMessage.Parameters["claims"]);
        Assert.Equal("0", context.ProtocolMessage.Parameters["max_age"]);
    }

    [Fact]
    public async Task A_step_up_challenge_without_a_context_asks_for_the_configured_one()
    {
        var context = new RedirectContext(new DefaultHttpContext { RequestServices = _services }, _scheme, _oidc,
            PortalSignIn.StepUpChallenge("/killswitch", null)) { ProtocolMessage = new OpenIdConnectMessage() };

        await _oidc.Events.RedirectToIdentityProvider(context);

        Assert.Contains("\"value\":\"c1\"", context.ProtocolMessage.Parameters["claims"], StringComparison.Ordinal);
    }

    [Fact]
    public void Only_sec_or_a_known_codeowner_may_view_a_security_sensitive_case()
    {
        var sensitive = new CaseStatus { CaseId = "AD-2026-000777", Tenant = "ssi-core", State = CaseStateName.Investigating, SecuritySensitive = true };
        var open = sensitive with { SecuritySensitive = false };
        ClaimsPrincipal member = Principal(MemberOid, ActorRole.PlanApprover, ActorRole.AiPlatformOwner);
        ClaimsPrincipal sec = Principal("0b1c2d3e-0000-4000-8000-0000000000e2", ActorRole.SecurityChampion);

        Assert.True(CaseAccess.MayView(member, open));
        Assert.False(CaseAccess.MayView(member, sensitive));
        Assert.False(CaseAccess.MayView(member, sensitive, ["0b1c2d3e-0000-4000-8000-0000000000ff"]));
        Assert.True(CaseAccess.MayView(member, sensitive, [MemberOid]));
        Assert.True(CaseAccess.MayView(sec, sensitive));
        Assert.False(CaseAccess.MayView(member, null));
        Assert.Equal([open], CaseAccess.Visible(member, [sensitive, open]));
    }

    private TokenValidatedContext Validated(Claim claim) =>
        new(new DefaultHttpContext { RequestServices = _services }, _scheme, _oidc,
            new ClaimsPrincipal(new ClaimsIdentity([new Claim(PortalClaims.ObjectId, MemberOid), claim], "oidc")), new AuthenticationProperties());

    private static ClaimsPrincipal Principal(string oid, params ActorRole[] roles) =>
        new(new ClaimsIdentity([new Claim(PortalClaims.ObjectId, oid), .. roles.Select(r => new Claim(PortalClaims.Roles, r.ToString()))], "test"));

    public void Dispose() => _services.Dispose();
}
