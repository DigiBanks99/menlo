using Menlo.Api.Auth;
using Menlo.Api.Tests.Fixtures;
using Menlo.Application.Common;
using Menlo.Application.Users;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Auth.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Claims;

namespace Menlo.Api.Tests.Integration.Users;

[ClassDataSource<UserPersistenceFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel("Users")]
public sealed class UserProvisioningIntegrationTests(UserPersistenceFixture fixture)
{
    [Test]
    public async Task GivenNewOidcUser_WhenTokenValidated_UserIsProvisioned()
    {
        (string externalId, string email, string displayName) = CreateProvisioningInput();
        MenloOidcEvents sut = new(fixture.Services);
        TokenValidatedContext context = CreateTokenValidatedContext(externalId, email, displayName);

        await sut.OnTokenValidated(context);

        using IServiceScope scope = fixture.Services.CreateScope();
        MenloDbContext db = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        ExternalUserId normalizedExternalId = new(externalId);
        User? user = await db.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(candidate => candidate.ExternalId == normalizedExternalId, TestContext.Current!.Execution.CancellationToken);

        ItShouldHaveProvisionedUser(user, email, displayName);
    }

    [Test]
    public async Task GivenExistingUser_WhenProvisioningCalled_NoDuplicate()
    {
        (string externalId, string email, string displayName) = CreateProvisioningInput();
        MenloOidcEvents sut = new(fixture.Services);

        await sut.OnTokenValidated(CreateTokenValidatedContext(externalId, email, displayName));
        await sut.OnTokenValidated(CreateTokenValidatedContext(externalId, $"updated-{email}", $"Updated {displayName}"));

        using IServiceScope scope = fixture.Services.CreateScope();
        MenloDbContext db = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        ExternalUserId normalizedExternalId = new(externalId);
        int userCount = await db.Users.CountAsync(user => user.ExternalId == normalizedExternalId, TestContext.Current!.Execution.CancellationToken);
        User persistedUser = await db.Users
            .AsNoTracking()
            .SingleAsync(user => user.ExternalId == normalizedExternalId, TestContext.Current!.Execution.CancellationToken);

        userCount.ShouldBe(1);
        persistedUser.Email.ShouldBe(email);
        persistedUser.DisplayName.ShouldBe(displayName);
    }

    [Test]
    public async Task GivenAnExistingUserWhoseNameChanged_WhenTokenValidated_SignInDoesNotChangeTheUserButQueuesTheUpdate()
    {
        (string externalId, string email, string displayName) = CreateProvisioningInput();
        MenloOidcEvents sut = new(fixture.Services);
        await sut.OnTokenValidated(CreateTokenValidatedContext(externalId, email, displayName));
        User stored = await FindUserAsync(externalId);
        DrainProfileUpdates();

        await sut.OnTokenValidated(CreateTokenValidatedContext(externalId, $"new-{email}", $"New {displayName}"));

        ItShouldNotHaveWaitedForTheUpdate(await FindUserAsync(externalId));
        ItShouldHaveQueuedTheSignInsValues(DrainProfileUpdates().ShouldHaveSingleItem());

        void ItShouldNotHaveWaitedForTheUpdate(User user)
        {
            user.Email.ShouldBe(email);
            user.DisplayName.ShouldBe(displayName);
        }

        void ItShouldHaveQueuedTheSignInsValues(UserProfileUpdate update) =>
            update.ShouldBe(new UserProfileUpdate(stored.Id, $"new-{email}", $"New {displayName}"));
    }

    [Test]
    public async Task GivenAnExistingUserWhoseProfileIsUnchanged_WhenTokenValidated_NothingIsQueued()
    {
        (string externalId, string email, string displayName) = CreateProvisioningInput();
        MenloOidcEvents sut = new(fixture.Services);
        await sut.OnTokenValidated(CreateTokenValidatedContext(externalId, email, displayName));
        DrainProfileUpdates();

        await sut.OnTokenValidated(CreateTokenValidatedContext(externalId, email, displayName));

        DrainProfileUpdates().ShouldBeEmpty();
    }

    [Test]
    public async Task GivenANewUser_WhenTokenValidated_NothingIsQueued()
    {
        (string externalId, string email, string displayName) = CreateProvisioningInput();
        DrainProfileUpdates();

        await new MenloOidcEvents(fixture.Services).OnTokenValidated(CreateTokenValidatedContext(externalId, email, displayName));

        DrainProfileUpdates().ShouldBeEmpty();
    }

    [Test]
    public async Task GivenAnExistingUserWhoseEmailChanged_WhenASessionWithoutAUserIdIsValidated_TheUpdateIsQueued()
    {
        (string externalId, string email, string displayName) = CreateProvisioningInput();
        await new MenloOidcEvents(fixture.Services).OnTokenValidated(CreateTokenValidatedContext(externalId, email, displayName));
        User stored = await FindUserAsync(externalId);
        DrainProfileUpdates();

        await MenloOidcEvents.OnValidatePrincipal(CreateValidatePrincipalContext(externalId, $"new-{email}", displayName));

        DrainProfileUpdates().ShouldHaveSingleItem().ShouldBe(new UserProfileUpdate(stored.Id, $"new-{email}", displayName));
    }

    private List<UserProfileUpdate> DrainProfileUpdates()
    {
        UserProfileUpdates updates = fixture.Services.GetRequiredService<UserProfileUpdates>();
        List<UserProfileUpdate> drained = [];
        while (updates.Reader.TryRead(out UserProfileUpdate? update))
        {
            drained.Add(update);
        }

        return drained;
    }

    [Test]
    public async Task GivenNewOidcUser_WhenTokenValidated_TheSessionCarriesTheUsersId()
    {
        (string externalId, string email, string displayName) = CreateProvisioningInput();
        MenloOidcEvents sut = new(fixture.Services);
        TokenValidatedContext context = CreateTokenValidatedContext(externalId, email, displayName);

        await sut.OnTokenValidated(context);

        User stored = await FindUserAsync(externalId);
        UserSessionClaims.FindUserId(context.Principal!).ShouldBe(stored.Id);
    }

    [Test]
    public async Task GivenASessionWithoutAUserId_WhenValidated_TheUserIsProvisionedAndTheSessionRenewed()
    {
        (string externalId, string email, string displayName) = CreateProvisioningInput();
        CookieValidatePrincipalContext context = CreateValidatePrincipalContext(externalId, email, displayName);

        await MenloOidcEvents.OnValidatePrincipal(context);

        User stored = await FindUserAsync(externalId);
        UserSessionClaims.FindUserId(context.Principal!).ShouldBe(stored.Id);
        context.ShouldRenew.ShouldBeTrue();
    }

    [Test]
    public async Task GivenASessionThatAlreadyHasAUserId_WhenValidated_NothingIsLookedUpOrChanged()
    {
        (string externalId, string email, string displayName) = CreateProvisioningInput();
        CookieValidatePrincipalContext context = CreateValidatePrincipalContext(
            externalId, email, displayName, new Claim(UserSessionClaims.UserIdClaimType, UserId.NewId().Value.ToString()));
        context.HttpContext.RequestServices = new ServiceCollection().BuildServiceProvider();

        await MenloOidcEvents.OnValidatePrincipal(context);

        context.ShouldRenew.ShouldBeFalse();
    }

    [Test]
    public async Task GivenASessionWithoutAnEmail_WhenValidated_NoUserIsCreatedAndNoClaimAdded()
    {
        (string externalId, _, string displayName) = CreateProvisioningInput();
        CookieValidatePrincipalContext context = CreateValidatePrincipalContext(externalId, "", displayName);

        await MenloOidcEvents.OnValidatePrincipal(context);

        UserSessionClaims.HasUserId(context.Principal!).ShouldBeFalse();
        context.ShouldRenew.ShouldBeFalse();
    }

    [Test]
    public async Task GivenAUserKeyedBySub_WhenTokenValidated_TheUserIsMovedToOidWithoutADuplicate()
    {
        (string oid, string email, string displayName) = CreateProvisioningInput();
        string sub = $"sub-{Guid.NewGuid():N}";
        User original = await UserApiTestData.ProvisionUserAsync(fixture.Services, sub, email, displayName);
        int usersBefore = await CountUsersAsync();
        TokenValidatedContext context = CreateTokenValidatedContext(oid, email, displayName, sub);

        await new MenloOidcEvents(fixture.Services).OnTokenValidated(context);

        User moved = await FindUserAsync(oid);
        moved.Id.ShouldBe(original.Id);
        UserSessionClaims.FindUserId(context.Principal!).ShouldBe(original.Id);
        (await UserApiTestData.FindByExternalIdAsync(fixture.Services, sub)).ShouldBeNull();
        (await CountUsersAsync()).ShouldBe(usersBefore);
    }

    [Test]
    public async Task GivenAUserKeyedBySub_WhenASessionWithoutAUserIdIsValidated_TheUserIsMovedToOid()
    {
        (string oid, string email, string displayName) = CreateProvisioningInput();
        string sub = $"sub-{Guid.NewGuid():N}";
        User original = await UserApiTestData.ProvisionUserAsync(fixture.Services, sub, email, displayName);
        int usersBefore = await CountUsersAsync();
        CookieValidatePrincipalContext context = CreateValidatePrincipalContext(
            oid, email, displayName, new Claim(ClaimTypes.NameIdentifier, sub));

        await MenloOidcEvents.OnValidatePrincipal(context);

        (await FindUserAsync(oid)).Id.ShouldBe(original.Id);
        (await CountUsersAsync()).ShouldBe(usersBefore);
    }

    [Test]
    public async Task GivenAUserKeyedByOidAndADifferentSub_WhenTokenValidated_NothingIsMoved()
    {
        (string oid, string email, string displayName) = CreateProvisioningInput();
        User original = await UserApiTestData.ProvisionUserAsync(fixture.Services, oid, email, displayName);
        string otherSub = $"sub-{Guid.NewGuid():N}";
        User other = await UserApiTestData.ProvisionUserAsync(fixture.Services, otherSub, $"other-{email}", "Other");

        await new MenloOidcEvents(fixture.Services).OnTokenValidated(CreateTokenValidatedContext(oid, email, displayName, otherSub));

        (await FindUserAsync(oid)).Id.ShouldBe(original.Id);
        (await FindUserAsync(otherSub)).Id.ShouldBe(other.Id);
    }

    private async Task<int> CountUsersAsync()
    {
        using IServiceScope scope = fixture.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<MenloDbContext>()
            .Users.CountAsync(TestContext.Current!.Execution.CancellationToken);
    }

    private async Task<User> FindUserAsync(string externalId)
    {
        using IServiceScope scope = fixture.Services.CreateScope();
        MenloDbContext db = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        ExternalUserId normalized = new(externalId);
        return await db.Users.AsNoTracking()
            .SingleAsync(user => user.ExternalId == normalized, TestContext.Current!.Execution.CancellationToken);
    }

    private CookieValidatePrincipalContext CreateValidatePrincipalContext(
        string externalId, string email, string displayName, params Claim[] extraClaims)
    {
        ClaimsPrincipal principal = new(new ClaimsIdentity(
        [
            new Claim("http://schemas.microsoft.com/identity/claims/objectidentifier", externalId),
            new Claim("http://schemas.microsoft.com/identity/claims/tenantid", UserPersistenceFixture.TenantId),
            new Claim(ClaimTypes.Email, email),
            new Claim(ClaimTypes.Name, displayName),
            .. extraClaims
        ], "Cookies"));

        DefaultHttpContext httpContext = new() { RequestServices = fixture.Services };
        AuthenticationScheme scheme = new("Cookies", "Cookies", typeof(TestAuthHandler));
        AuthenticationTicket ticket = new(principal, "Cookies");
        return new CookieValidatePrincipalContext(httpContext, scheme, new CookieAuthenticationOptions(), ticket);
    }

    private static TokenValidatedContext CreateTokenValidatedContext(
        string externalId, string email, string displayName, string? sub = null)
    {
        ClaimsPrincipal principal = new(new ClaimsIdentity(
        [
            new Claim("http://schemas.microsoft.com/identity/claims/objectidentifier", externalId),
            new Claim("http://schemas.microsoft.com/identity/claims/tenantid", UserPersistenceFixture.TenantId),
            new Claim(ClaimTypes.NameIdentifier, sub ?? $"sub-{Guid.NewGuid():N}"),
            new Claim(ClaimTypes.Email, email),
            new Claim(ClaimTypes.Name, displayName)
        ], "oidc"));

        DefaultHttpContext httpContext = new();
        AuthenticationScheme scheme = new("oidc", "oidc", typeof(TestAuthHandler));
        return new TokenValidatedContext(httpContext, scheme, new OpenIdConnectOptions(), principal, new AuthenticationProperties());
    }

    private static (string externalId, string email, string displayName) CreateProvisioningInput()
    {
        string uniqueSuffix = Guid.NewGuid().ToString("N");
        return ($"external-{uniqueSuffix}", $"user-{uniqueSuffix}@menlo.app", $"User {uniqueSuffix}");
    }

    private static void ItShouldHaveProvisionedUser(User? user, string expectedEmail, string expectedDisplayName)
    {
        user.ShouldNotBeNull();
        user.Email.ShouldBe(expectedEmail);
        user.DisplayName.ShouldBe(expectedDisplayName);
    }
}
