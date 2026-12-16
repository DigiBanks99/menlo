using CSharpFunctionalExtensions;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Auth.Errors;
using Menlo.Lib.Auth.Events;
using Menlo.Lib.Auth.ValueObjects;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.Enums;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Users.Events;
using Shouldly;

namespace Menlo.Lib.Tests.Auth.Entities;

/// <summary>
/// Tests for User aggregate root.
/// </summary>
public sealed class UserTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 15, 8, 30, 0, TimeSpan.Zero);

    [Test]
    public void GivenValidUserData_WhenCreatingUser()
    {
        ExternalUserId externalId = new("external-123");
        string email = "test@example.com";
        string displayName = "Test User";

        Result<User, AuthError> result = User.Create(externalId, email, displayName, Now);

        ItShouldSucceed(result);
        ItShouldHaveExternalId(result, externalId);
        ItShouldHaveEmail(result, email);
        ItShouldHaveDisplayName(result, displayName);
        ItShouldHaveValidId(result);
        ItShouldHaveFirstLoggedInNow(result);
        ItShouldRaiseUserProvisionedEventAtNow(result);
    }

    [Test]
    public void GivenANewExternalId_WhenChangingExternalId()
    {
        User user = User.Create(new ExternalUserId("old-sub"), "test@example.com", "Test User", Now).Value;
        UserId id = user.Id;

        user.ChangeExternalId(new ExternalUserId("new-oid"));

        user.ExternalId.ShouldBe(new ExternalUserId("new-oid"));
        user.Id.ShouldBe(id);
        user.Email.ShouldBe("test@example.com");
    }

    [Test]
    public void GivenAnEmptyExternalId_WhenChangingExternalId()
    {
        User user = User.Create(new ExternalUserId("old-sub"), "test@example.com", "Test User", Now).Value;

        Should.Throw<ArgumentException>(() => user.ChangeExternalId(new ExternalUserId(" ")));

        user.ExternalId.ShouldBe(new ExternalUserId("old-sub"));
    }

    [Test]
    public void GivenANewEmailAndName_WhenUpdatingTheProfile()
    {
        User user = User.Create(new ExternalUserId("oid"), "old@example.com", "Old Name", Now).Value;

        bool changed = user.UpdateProfile("  new@example.com ", " New Name  ");

        changed.ShouldBeTrue();
        user.Email.ShouldBe("new@example.com");
        user.DisplayName.ShouldBe("New Name");
    }

    [Test]
    public void GivenTheSameEmailAndName_WhenUpdatingTheProfile()
    {
        User user = User.Create(new ExternalUserId("oid"), "same@example.com", "Same Name", Now).Value;

        user.DiffersFrom(" same@example.com", "Same Name ").ShouldBeFalse();
        user.UpdateProfile(" same@example.com", "Same Name ").ShouldBeFalse();
        user.Email.ShouldBe("same@example.com");
        user.DisplayName.ShouldBe("Same Name");
    }

    [Test]
    [Arguments(null, null)]
    [Arguments("", " ")]
    public void GivenBlankValues_WhenUpdatingTheProfile(string? email, string? displayName)
    {
        User user = User.Create(new ExternalUserId("oid"), "kept@example.com", "Kept Name", Now).Value;

        user.DiffersFrom(email, displayName).ShouldBeFalse();
        user.UpdateProfile(email, displayName).ShouldBeFalse();
        user.Email.ShouldBe("kept@example.com");
        user.DisplayName.ShouldBe("Kept Name");
    }

    [Test]
    public void GivenOnlyANewName_WhenUpdatingTheProfile()
    {
        User user = User.Create(new ExternalUserId("oid"), "kept@example.com", "Old Name", Now).Value;

        user.DiffersFrom(null, "New Name").ShouldBeTrue();
        user.UpdateProfile(null, "New Name").ShouldBeTrue();
        user.Email.ShouldBe("kept@example.com");
        user.DisplayName.ShouldBe("New Name");
    }

    [Test]
    public void GivenEmailWithWhitespace_WhenCreatingUser()
    {
        ExternalUserId externalId = new("external-123");
        string email = "  test@example.com  ";
        string displayName = "Test User";

        Result<User, AuthError> result = User.Create(externalId, email, displayName, Now);

        ItShouldSucceed(result);
        ItShouldHaveTrimmedEmail(result, "test@example.com");
    }

    [Test]
    public void GivenDisplayNameWithWhitespace_WhenCreatingUser()
    {
        ExternalUserId externalId = new("external-123");
        string email = "test@example.com";
        string displayName = "  Test User  ";

        Result<User, AuthError> result = User.Create(externalId, email, displayName, Now);

        ItShouldSucceed(result);
        ItShouldHaveTrimmedDisplayName(result, "Test User");
    }

    [Test]
    public void GivenEmptyExternalId_WhenCreatingUser()
    {
        ExternalUserId externalId = new("");
        string email = "test@example.com";
        string displayName = "Test User";

        Result<User, AuthError> result = User.Create(externalId, email, displayName, Now);

        ItShouldFail(result);
        ItShouldBeInvalidUserDataError(result);
        ItShouldHaveReasonContaining(result, "External ID");
    }

    [Test]
    public void GivenWhitespaceExternalId_WhenCreatingUser()
    {
        ExternalUserId externalId = new("   ");
        string email = "test@example.com";
        string displayName = "Test User";

        Result<User, AuthError> result = User.Create(externalId, email, displayName, Now);

        ItShouldFail(result);
        ItShouldBeInvalidUserDataError(result);
        ItShouldHaveReasonContaining(result, "External ID");
    }

    [Test]
    public void GivenEmptyEmail_WhenCreatingUser()
    {
        ExternalUserId externalId = new("external-123");
        string email = "";
        string displayName = "Test User";

        Result<User, AuthError> result = User.Create(externalId, email, displayName, Now);

        ItShouldFail(result);
        ItShouldBeInvalidUserDataError(result);
        ItShouldHaveReasonContaining(result, "Email");
    }

    [Test]
    public void GivenWhitespaceEmail_WhenCreatingUser()
    {
        ExternalUserId externalId = new("external-123");
        string email = "   ";
        string displayName = "Test User";

        Result<User, AuthError> result = User.Create(externalId, email, displayName, Now);

        ItShouldFail(result);
        ItShouldBeInvalidUserDataError(result);
        ItShouldHaveReasonContaining(result, "Email");
    }

    [Test]
    public void GivenEmptyDisplayName_WhenCreatingUser()
    {
        ExternalUserId externalId = new("external-123");
        string email = "test@example.com";
        string displayName = "";

        Result<User, AuthError> result = User.Create(externalId, email, displayName, Now);

        ItShouldFail(result);
        ItShouldBeInvalidUserDataError(result);
        ItShouldHaveReasonContaining(result, "Display name");
    }

    [Test]
    public void GivenWhitespaceDisplayName_WhenCreatingUser()
    {
        ExternalUserId externalId = new("external-123");
        string email = "test@example.com";
        string displayName = "   ";

        Result<User, AuthError> result = User.Create(externalId, email, displayName, Now);

        ItShouldFail(result);
        ItShouldBeInvalidUserDataError(result);
        ItShouldHaveReasonContaining(result, "Display name");
    }

    [Test]
    public void GivenValidUser_WhenRecordingLogin()
    {
        ExternalUserId externalId = new("external-123");
        string email = "test@example.com";
        string displayName = "Test User";
        Result<User, AuthError> createResult = User.Create(externalId, email, displayName, Now);
        User user = createResult.Value;
        DateTimeOffset loginTime = Now.AddHours(1);

        user.ClearDomainEvents();
        user.RecordLogin(loginTime);

        ItShouldHaveLastLoginAt(user, loginTime);
        ItShouldHaveDomainEvent(user);
        ItShouldHaveUserLoggedInEvent(user, loginTime);
    }

    [Test]
    public void GivenValidUser_WhenRecordingMultipleLogins()
    {
        ExternalUserId externalId = new("external-123");
        string email = "test@example.com";
        string displayName = "Test User";
        Result<User, AuthError> createResult = User.Create(externalId, email, displayName, Now);
        User user = createResult.Value;
        DateTimeOffset firstLogin = Now.AddDays(1);
        DateTimeOffset secondLogin = Now.AddDays(2);

        user.ClearDomainEvents();
        user.RecordLogin(firstLogin);
        user.RecordLogin(secondLogin);

        ItShouldHaveLastLoginAt(user, secondLogin);
        ItShouldHaveMultipleDomainEvents(user, 2);
    }

    [Test]
    public void GivenValidUser_WhenClearingDomainEvents()
    {
        ExternalUserId externalId = new("external-123");
        string email = "test@example.com";
        string displayName = "Test User";
        Result<User, AuthError> createResult = User.Create(externalId, email, displayName, Now);
        User user = createResult.Value;
        DateTimeOffset loginTime = Now.AddHours(1);
        user.RecordLogin(loginTime);

        user.ClearDomainEvents();

        ItShouldHaveNoDomainEvents(user);
    }

    [Test]
    public void GivenValidUser_WhenAuditingForCreate()
    {
        ExternalUserId externalId = new("external-123");
        string email = "test@example.com";
        string displayName = "Test User";
        Result<User, AuthError> createResult = User.Create(externalId, email, displayName, Now);
        User user = createResult.Value;
        IAuditStampFactory factory = CreateAuditStampFactory();

        user.Audit(factory, AuditOperation.Create);

        ItShouldHaveCreatedBy(user);
        ItShouldHaveCreatedAt(user);
        ItShouldHaveModifiedBy(user);
        ItShouldHaveModifiedAt(user);
    }

    [Test]
    public void GivenValidUser_WhenAuditingForUpdate()
    {
        ExternalUserId externalId = new("external-123");
        string email = "test@example.com";
        string displayName = "Test User";
        Result<User, AuthError> createResult = User.Create(externalId, email, displayName, Now);
        User user = createResult.Value;
        IAuditStampFactory factory = CreateAuditStampFactory();

        user.Audit(factory, AuditOperation.Update);

        ItShouldNotHaveCreatedBy(user);
        ItShouldNotHaveCreatedAt(user);
        ItShouldHaveModifiedBy(user);
        ItShouldHaveModifiedAt(user);
    }

    // Assertion Helpers
    private static void ItShouldSucceed(Result<User, AuthError> result)
    {
        result.IsSuccess.ShouldBeTrue();
    }

    private static void ItShouldFail(Result<User, AuthError> result)
    {
        result.IsFailure.ShouldBeTrue();
    }

    private static void ItShouldHaveExternalId(Result<User, AuthError> result, ExternalUserId expectedId)
    {
        result.Value.ExternalId.ShouldBe(expectedId);
    }

    private static void ItShouldHaveEmail(Result<User, AuthError> result, string expectedEmail)
    {
        result.Value.Email.ShouldBe(expectedEmail);
    }

    private static void ItShouldHaveTrimmedEmail(Result<User, AuthError> result, string expectedEmail)
    {
        result.Value.Email.ShouldBe(expectedEmail);
    }

    private static void ItShouldHaveDisplayName(Result<User, AuthError> result, string expectedDisplayName)
    {
        result.Value.DisplayName.ShouldBe(expectedDisplayName);
    }

    private static void ItShouldHaveTrimmedDisplayName(Result<User, AuthError> result, string expectedDisplayName)
    {
        result.Value.DisplayName.ShouldBe(expectedDisplayName);
    }

    private static void ItShouldHaveValidId(Result<User, AuthError> result)
    {
        result.Value.Id.Value.ShouldNotBe(Guid.Empty);
    }

    private static void ItShouldHaveFirstLoggedInNow(Result<User, AuthError> result)
    {
        result.Value.LastLoginAt.ShouldBe(Now);
    }

    private static void ItShouldRaiseUserProvisionedEventAtNow(Result<User, AuthError> result)
    {
        UserProvisionedEvent provisioned = result.Value.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<UserProvisionedEvent>();
        provisioned.UserId.ShouldBe(result.Value.Id.Value);
        provisioned.Timestamp.ShouldBe(Now);
    }

    private static void ItShouldBeInvalidUserDataError(Result<User, AuthError> result)
    {
        result.Error.ShouldBeOfType<InvalidUserDataError>();
    }

    private static void ItShouldHaveReasonContaining(Result<User, AuthError> result, string expectedSubstring)
    {
        InvalidUserDataError error = (InvalidUserDataError)result.Error;
        error.Reason.ShouldContain(expectedSubstring);
    }

    private static void ItShouldHaveLastLoginAt(User user, DateTimeOffset expectedTime)
    {
        user.LastLoginAt.ShouldNotBeNull();
        user.LastLoginAt.Value.ShouldBe(expectedTime);
    }

    private static void ItShouldHaveDomainEvent(User user)
    {
        user.DomainEvents.Count.ShouldBe(1);
    }

    private static void ItShouldHaveUserLoggedInEvent(User user, DateTimeOffset expectedTime)
    {
        IDomainEvent domainEvent = user.DomainEvents.First();
        domainEvent.ShouldBeOfType<UserLoggedInEvent>();
        UserLoggedInEvent loginEvent = (UserLoggedInEvent)domainEvent;
        loginEvent.UserId.ShouldBe(user.Id);
        loginEvent.Timestamp.ShouldBe(expectedTime);
    }

    private static void ItShouldHaveMultipleDomainEvents(User user, int expectedCount)
    {
        user.DomainEvents.Count.ShouldBe(expectedCount);
    }

    private static void ItShouldHaveNoDomainEvents(User user)
    {
        user.DomainEvents.ShouldBeEmpty();
    }

    private static void ItShouldHaveCreatedBy(User user)
    {
        user.CreatedBy.ShouldNotBeNull();
    }

    private static void ItShouldHaveCreatedAt(User user)
    {
        user.CreatedAt.ShouldNotBeNull();
    }

    private static void ItShouldHaveModifiedBy(User user)
    {
        user.ModifiedBy.ShouldNotBeNull();
    }

    private static void ItShouldHaveModifiedAt(User user)
    {
        user.ModifiedAt.ShouldNotBeNull();
    }

    private static void ItShouldNotHaveCreatedBy(User user)
    {
        user.CreatedBy.ShouldBeNull();
    }

    private static void ItShouldNotHaveCreatedAt(User user)
    {
        user.CreatedAt.ShouldBeNull();
    }

    // Test Setup Helpers
    private sealed class FakeAuditStampFactory(AuditStamp stamp) : IAuditStampFactory
    {
        private readonly AuditStamp _stamp = stamp;

        public AuditStamp CreateStamp() => _stamp;
    }

    private static IAuditStampFactory CreateAuditStampFactory()
    {
        UserId actorId = UserId.NewId();
        return new FakeAuditStampFactory(new AuditStamp(actorId, Now));
    }
}


