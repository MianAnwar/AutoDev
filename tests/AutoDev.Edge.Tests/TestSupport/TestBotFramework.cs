using System.Security.Cryptography;
using AutoDev.Edge.Security.Verification;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace AutoDev.Edge.Tests.TestSupport;

/// <summary>A locally generated Bot Framework issuer: an RSA key, OpenID metadata with endorsements, and token minting.</summary>
public sealed class TestBotFramework : IDisposable
{
    public const string AppId = "11111111-2222-3333-4444-555555555555";
    public const string ServiceUrl = "https://smba.trafficmanager.net/amer/";
    public const string TenantId = "example-tenant-0000";

    private readonly RSA _rsa = RSA.Create(2048);

    public TestBotFramework(string keyId = "bf-test-key", params string[] endorsements)
    {
        Key = new RsaSecurityKey(_rsa) { KeyId = keyId };
        JsonWebKey jwk = JsonWebKeyConverter.ConvertFromRSASecurityKey(Key);
        jwk.AdditionalData["endorsements"] = (endorsements.Length == 0 ? ["msteams"] : endorsements).ToList();
        var configuration = new OpenIdConnectConfiguration { Issuer = TeamsOptions.DefaultIssuer, JsonWebKeySet = new JsonWebKeySet() };
        configuration.JsonWebKeySet.Keys.Add(jwk);
        configuration.SigningKeys.Add(Key);
        Metadata = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
    }

    public RsaSecurityKey Key { get; }

    public IConfigurationManager<OpenIdConnectConfiguration> Metadata { get; }

    public static TeamsOptions Options() => new() { AppId = AppId, AllowedTenantIds = [TenantId] };

    /// <summary>A Bot Connector token for <paramref name="audience"/> and <paramref name="serviceUrl"/>.</summary>
    public string CreateToken(DateTimeOffset now, string audience = AppId, string serviceUrl = ServiceUrl, TimeSpan? lifetime = null,
        SecurityKey? signingKey = null) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = TeamsOptions.DefaultIssuer,
            Audience = audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = (now + (lifetime ?? TimeSpan.FromMinutes(30))).UtcDateTime,
            Claims = new Dictionary<string, object> { ["serviceurl"] = serviceUrl },
            SigningCredentials = new SigningCredentials(signingKey ?? Key, SecurityAlgorithms.RsaSha256),
        });

    public void Dispose() => _rsa.Dispose();
}
