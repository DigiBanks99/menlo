using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using System.Security.Claims;
using System.Security.Cryptography;

namespace Menlo.Api.Tests.Mcp;

/// <summary>A stand-in for Entra ID: it signs tokens with its own key, and the API trusts that key in place of the tenant's.</summary>
internal sealed class McpTestIssuer
{
    public const string TenantId = "7c1a2c4e-0000-4000-8000-000000000001";
    public const string Audience = "5e1b0c3a-0000-4000-8000-000000000002";
    public const string Scope = "mcp.access";
    public static readonly string Issuer = $"https://login.test/{TenantId}/v2.0";

    private readonly RsaSecurityKey _key = new(RSA.Create(2048)) { KeyId = "mcp-test" };

    public StaticConfigurationManager<OpenIdConnectConfiguration> Configuration()
    {
        OpenIdConnectConfiguration configuration = new() { Issuer = Issuer };
        configuration.SigningKeys.Add(_key);
        return new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
    }

    /// <summary>Issues a token for a member by default; each argument can be changed to break one rule.</summary>
    public string Issue(
        string? oid = "00000000-0000-4000-8000-0000000000aa",
        string sub = "pairwise-sub-for-the-claude-client",
        string tid = TenantId,
        string audience = Audience,
        string issuer = "",
        string? scp = Scope,
        string[]? roles = null)
    {
        List<Claim> claims = [new("sub", sub), new("tid", tid), new("name", "Test Member")];
        if (oid is not null)
        {
            claims.Add(new Claim("oid", oid));
        }

        if (scp is not null)
        {
            claims.Add(new Claim("scp", scp));
        }

        foreach (string role in roles ?? [])
        {
            claims.Add(new Claim("roles", role));
        }

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Issuer = string.IsNullOrEmpty(issuer) ? Issuer : issuer,
            Audience = audience,
            Expires = TimeProvider.System.GetUtcNow().UtcDateTime.AddMinutes(10),
            SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.RsaSha256)
        });
    }
}
