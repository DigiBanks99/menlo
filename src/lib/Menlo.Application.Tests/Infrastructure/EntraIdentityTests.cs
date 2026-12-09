using Menlo.Application.Auth;
using Shouldly;
using System.Security.Claims;

namespace Menlo.Application.Tests.Infrastructure;

public sealed class EntraIdentityTests
{
    private const string Tenant = "tenant-1";
    private const string ObjectIdentifierUri = "http://schemas.microsoft.com/identity/claims/objectidentifier";
    private const string TenantIdentifierUri = "http://schemas.microsoft.com/identity/claims/tenantid";

    [Test]
    public void GivenTheShortClaimNames_WhenFindingTheObjectId()
    {
        string? result = EntraIdentity.FindObjectId(Principal(new Claim("oid", "o-1"), new Claim("tid", Tenant)), Tenant);

        result.ShouldBe("o-1");
    }

    [Test]
    public void GivenTheMappedClaimNames_WhenFindingTheObjectId()
    {
        string? result = EntraIdentity.FindObjectId(
            Principal(new Claim(ObjectIdentifierUri, "o-1"), new Claim(TenantIdentifierUri, Tenant)), Tenant);

        result.ShouldBe("o-1");
    }

    [Test]
    public void GivenAnotherTenant_WhenFindingTheObjectId()
    {
        string? result = EntraIdentity.FindObjectId(Principal(new Claim("oid", "o-1"), new Claim("tid", "other")), Tenant);

        result.ShouldBeNull();
    }

    [Test]
    public void GivenNoTenantClaim_WhenFindingTheObjectId()
    {
        EntraIdentity.FindObjectId(Principal(new Claim("oid", "o-1")), Tenant).ShouldBeNull();
    }

    [Test]
    public void GivenNoConfiguredTenant_WhenFindingTheObjectId()
    {
        EntraIdentity.FindObjectId(Principal(new Claim("oid", "o-1"), new Claim("tid", "")), "").ShouldBeNull();
    }

    [Test]
    [Arguments("sub")]
    [Arguments("appid")]
    [Arguments("azp")]
    [Arguments(ClaimTypes.NameIdentifier)]
    public void GivenOnlyAnotherIdentityClaim_WhenFindingTheObjectId(string claimType)
    {
        EntraIdentity.FindObjectId(Principal(new Claim(claimType, "x"), new Claim("tid", Tenant)), Tenant).ShouldBeNull();
    }

    [Test]
    [Arguments("sub")]
    [Arguments(ClaimTypes.NameIdentifier)]
    public void GivenTheSubUnderEitherName_WhenFindingTheSubject(string claimType)
    {
        EntraIdentity.FindSubject(Principal(new Claim(claimType, "s-1"))).ShouldBe("s-1");
    }

    private static ClaimsPrincipal Principal(params Claim[] claims) => new(new ClaimsIdentity(claims));
}
