using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using System.Security.Claims;
using System.Security.Cryptography;

namespace Menlo.EvalHost;

/// <summary>
/// A stand-in for Entra ID, as <c>McpTestIssuer</c> is in the API tests: it signs tokens with a key of its own, and the
/// connector's bearer scheme trusts that key in place of the tenant's.
/// </summary>
internal sealed class EvalTokenIssuer
{
    public const string TenantId = "7c1a2c4e-0000-4000-8000-000000000001";
    public const string Audience = "5e1b0c3a-0000-4000-8000-000000000002";
    public const string Scope = "mcp.access";
    public const string MemberOid = "00000000-0000-4000-8000-0000000000aa";
    public static readonly string Issuer = $"https://login.test/{TenantId}/v2.0";

    private readonly RsaSecurityKey _key = new(RSA.Create(2048)) { KeyId = "eval-host" };

    public StaticConfigurationManager<OpenIdConnectConfiguration> Configuration()
    {
        OpenIdConnectConfiguration configuration = new() { Issuer = Issuer };
        configuration.SigningKeys.Add(_key);
        return new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
    }

    /// <summary>A token for the eval member, valid for <paramref name="lifetime"/>.</summary>
    public string Issue(TimeProvider time, TimeSpan lifetime) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(
            [
                new Claim("sub", "eval-host"),
                new Claim("tid", TenantId),
                new Claim("name", "Eval Member"),
                new Claim("oid", MemberOid),
                new Claim("scp", Scope)
            ]),
            Issuer = Issuer,
            Audience = Audience,
            Expires = time.GetUtcNow().UtcDateTime.Add(lifetime),
            SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.RsaSha256)
        });
}
