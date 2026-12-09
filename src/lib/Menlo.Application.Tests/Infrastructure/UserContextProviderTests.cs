using CSharpFunctionalExtensions;
using Menlo.Application.Auth;
using Menlo.Application.Tests.Fixtures;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Auth.Errors;
using Menlo.Lib.Auth.Models;
using Menlo.Lib.Auth.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Shouldly;
using System.Security.Claims;

namespace Menlo.Application.Tests.Infrastructure;

public sealed class UserContextProviderUnitTests
{
    private static IHttpContextAccessor CreateAccessor(params Claim[] claims)
    {
        IHttpContextAccessor accessor = Substitute.For<IHttpContextAccessor>();
        DefaultHttpContext httpContext = new();
        httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(claims));
        accessor.HttpContext.Returns(httpContext);
        return accessor;
    }

    private static IHttpContextAccessor CreateAccessorWithNullContext()
    {
        IHttpContextAccessor accessor = Substitute.For<IHttpContextAccessor>();
        accessor.HttpContext.Returns((HttpContext?)null);
        return accessor;
    }

    private static IUserContext CreateUserContext(params User[] users)
    {
        IUserContext userContext = Substitute.For<IUserContext>();
        DbSet<User> dbSet = DbSetMock.Create(users);
        userContext.Users.Returns(dbSet);
        return userContext;
    }

    [Test]
    public async Task GetUserContextAsync_WithNullHttpContext_ReturnsUnauthenticatedError()
    {
        UserContextProvider sut = new(CreateAccessorWithNullContext(), CreateUserContext(), Tenant);

        Result<UserContext, AuthError> result = await sut.GetUserContextAsync(TestContext.Current!.Execution.CancellationToken);

        ItShouldBeUnauthenticated(result);
    }

    [Test]
    public async Task GetUserContextAsync_WithNoClaims_ReturnsUnauthenticatedError()
    {
        UserContextProvider sut = new(CreateAccessor(), CreateUserContext(), Tenant);

        Result<UserContext, AuthError> result = await sut.GetUserContextAsync(TestContext.Current!.Execution.CancellationToken);

        ItShouldBeUnauthenticated(result);
    }

    [Test]
    public async Task GetUserContextAsync_WithOidAndTid_ResolvesUser()
    {
        ExternalUserId externalId = new("oid-user-id");
        User user = CreateUser(externalId);
        UserContextProvider sut = new(CreateAccessor(new Claim("oid", externalId.Value), TenantClaim()), CreateUserContext(user), Tenant);

        Result<UserContext, AuthError> result = await sut.GetUserContextAsync(TestContext.Current!.Execution.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        result.Value.UserId.ShouldBe(user.Id);
    }

    [Test]
    public async Task GetUserContextAsync_WithMappedOidAndTid_ResolvesUser()
    {
        ExternalUserId externalId = new("mapped-oid-user-id");
        User user = CreateUser(externalId);
        UserContextProvider sut = new(
            CreateAccessor(new Claim(ObjectIdentifierUri, externalId.Value), new Claim(TenantIdentifierUri, TenantId)),
            CreateUserContext(user),
            Tenant);

        Result<UserContext, AuthError> result = await sut.GetUserContextAsync(TestContext.Current!.Execution.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        result.Value.UserId.ShouldBe(user.Id);
    }

    [Test]
    public async Task GetUserContextAsync_WithTheSameOidAndADifferentSub_ResolvesTheSameUser()
    {
        ExternalUserId externalId = new("oid-user-id");
        User user = CreateUser(externalId);
        UserContextProvider sut = new(
            CreateAccessor(new Claim("oid", externalId.Value), TenantClaim(), new Claim("sub", "a-different-sub")),
            CreateUserContext(user),
            Tenant);

        Result<UserContext, AuthError> result = await sut.GetUserContextAsync(TestContext.Current!.Execution.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        result.Value.UserId.ShouldBe(user.Id);
    }

    [Test]
    [Arguments("sub")]
    [Arguments("appid")]
    [Arguments("azp")]
    [Arguments("http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier")]
    public async Task GetUserContextAsync_WithOnlyAnotherIdentityClaim_ReturnsUnauthenticatedError(string claimType)
    {
        ExternalUserId externalId = new("some-user-id");
        User user = CreateUser(externalId);
        UserContextProvider sut = new(CreateAccessor(new Claim(claimType, externalId.Value), TenantClaim()), CreateUserContext(user), Tenant);

        Result<UserContext, AuthError> result = await sut.GetUserContextAsync(TestContext.Current!.Execution.CancellationToken);

        ItShouldBeUnauthenticated(result);
    }

    [Test]
    [Arguments("another-tenant")]
    [Arguments(null)]
    public async Task GetUserContextAsync_WithATenantThatIsNotTheConfiguredOne_ReturnsUnauthenticatedError(string? tenantId)
    {
        ExternalUserId externalId = new("oid-user-id");
        User user = CreateUser(externalId);
        Claim[] claims = tenantId is null
            ? [new Claim("oid", externalId.Value)]
            : [new Claim("oid", externalId.Value), new Claim("tid", tenantId)];
        UserContextProvider sut = new(CreateAccessor(claims), CreateUserContext(user), Tenant);

        Result<UserContext, AuthError> result = await sut.GetUserContextAsync(TestContext.Current!.Execution.CancellationToken);

        ItShouldBeUnauthenticated(result);
    }

    [Test]
    public async Task GetUserContextAsync_UserNotFound_ReturnsUserNotFoundError()
    {
        UserContextProvider sut = new(CreateAccessor(new Claim("oid", "unknown-user"), TenantClaim()), CreateUserContext(), Tenant);

        Result<UserContext, AuthError> result = await sut.GetUserContextAsync(TestContext.Current!.Execution.CancellationToken);

        result.IsFailure.ShouldBeTrue();
        UserNotFoundError error = result.Error.ShouldBeOfType<UserNotFoundError>();
        error.ExternalId.ShouldBe("unknown-user");
    }

    private const string TenantId = "test-tenant-id";
    private const string ObjectIdentifierUri = "http://schemas.microsoft.com/identity/claims/objectidentifier";
    private const string TenantIdentifierUri = "http://schemas.microsoft.com/identity/claims/tenantid";
    private static readonly EntraTenant Tenant = new(TenantId);

    private static Claim TenantClaim() => new("tid", TenantId);

    private static void ItShouldBeUnauthenticated(Result<UserContext, AuthError> result)
    {
        result.IsFailure.ShouldBeTrue();
        result.Error.ShouldBeOfType<UnauthenticatedError>();
    }

    private static User CreateUser(ExternalUserId externalId) =>
        User.Create(externalId, "user@test.com", "Test User", TestClock.Start).Value;
}

[ClassDataSource<PersistenceFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel("Persistence")]
public sealed class UserContextProviderIntegrationTests(PersistenceFixture fixture)
{
    [Test]
    public async Task GetUserContextAsync_WithRealUser_ReturnsCorrectUserContext()
    {
        using IServiceScope scope = fixture.Services.CreateScope();
        IUserContext userContext = scope.ServiceProvider.GetRequiredService<IUserContext>();

        ExternalUserId externalId = new($"integration-{Guid.NewGuid():N}");
        User user = User.Create(
            externalId,
            $"integration-{Guid.NewGuid():N}@test.com",
            "Integration Test User",
            TestClock.Start).Value;

        userContext.Users.Add(user);
        await userContext.SaveChangesAsync(TestContext.Current!.Execution.CancellationToken);

        IHttpContextAccessor accessor = Substitute.For<IHttpContextAccessor>();
        DefaultHttpContext httpContext = new();
        httpContext.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("oid", externalId.Value), new Claim("tid", PersistenceFixture.TenantId)]));
        accessor.HttpContext.Returns(httpContext);

        UserContextProvider sut = new(accessor, userContext, new EntraTenant(PersistenceFixture.TenantId));

        Result<UserContext, AuthError> result = await sut.GetUserContextAsync(TestContext.Current!.Execution.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        result.Value.UserId.ShouldBe(user.Id);
        result.Value.UserId.ShouldBe(user.Id);
    }
}
