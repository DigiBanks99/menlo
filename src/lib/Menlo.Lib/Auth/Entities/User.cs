using CSharpFunctionalExtensions;
using Menlo.Lib.Auth.Errors;
using Menlo.Lib.Auth.Events;
using Menlo.Lib.Auth.ValueObjects;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.Enums;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Users.Events;

namespace Menlo.Lib.Auth.Entities;

/// <summary>
/// Aggregate root representing a system user linked to an external identity provider.
/// </summary>
public sealed class User : IAggregateRoot<UserId>, IHasDomainEvents, IAuditable, ISoftDeletable
{
    private readonly List<IDomainEvent> _domainEvents = [];

    /// <summary>
    /// Private constructor for EF Core hydration.
    /// EF Core can use this constructor to set all properties via constructor binding.
    /// </summary>
    private User(
        UserId id,
        ExternalUserId externalId,
        string email,
        string displayName,
        DateTimeOffset? lastLoginAt,
        bool isDeleted,
        DateTimeOffset? deletedAt,
        UserId? deletedBy)
    {
        Id = id;
        ExternalId = externalId;
        Email = email;
        DisplayName = displayName;
        LastLoginAt = lastLoginAt;

        IsDeleted = isDeleted;
        DeletedAt = deletedAt;
        DeletedBy = deletedBy;
    }

    /// <summary>
    /// Gets the unique identifier for this user.
    /// </summary>
    public UserId Id { get; }

    /// <summary>
    /// Gets the external identity provider's user identifier.
    /// </summary>
    public ExternalUserId ExternalId { get; private set; }

    /// <summary>
    /// Gets the user's email address.
    /// </summary>
    public string Email { get; private set; }

    /// <summary>
    /// Gets the user's display name.
    /// </summary>
    public string DisplayName { get; private set; }

    /// <summary>
    /// Gets when the user last logged in.
    /// </summary>
    public DateTimeOffset? LastLoginAt { get; private set; }

    // IAuditable implementation
    private AuditInfo _audit;

    /// <summary>
    /// Who created and last modified this, and when. The <see cref="IAuditable"/> members read from it.
    /// </summary>
    public AuditInfo AuditInfo => _audit;

    /// <inheritdoc />
    public UserId? CreatedBy => _audit.CreatedBy;

    /// <inheritdoc />
    public DateTimeOffset? CreatedAt => _audit.CreatedAt;

    /// <inheritdoc />
    public UserId? ModifiedBy => _audit.ModifiedBy;

    /// <inheritdoc />
    public DateTimeOffset? ModifiedAt => _audit.ModifiedAt;

    // ISoftDeletable implementation
    /// <inheritdoc />
    public bool IsDeleted { get; private set; }

    /// <inheritdoc />
    public DateTimeOffset? DeletedAt { get; private set; }

    /// <inheritdoc />
    public UserId? DeletedBy { get; private set; }

    /// <summary>
    /// Marks this entity as soft-deleted. Called by the SoftDeleteInterceptor.
    /// </summary>
    public void Delete(ISoftDeleteStampFactory factory)
    {
        SoftDeleteStamp stamp = factory.CreateStamp();
        IsDeleted = true;
        DeletedBy = stamp.ActorId;
        DeletedAt = stamp.Timestamp;
    }

    // IHasDomainEvents implementation
    /// <inheritdoc />
    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents.AsReadOnly();

    /// <inheritdoc />
    public void AddDomainEvent<TEvent>(TEvent domainEvent) where TEvent : IDomainEvent
    {
        _domainEvents.Add(domainEvent);
    }

    /// <inheritdoc />
    public void ClearDomainEvents()
    {
        _domainEvents.Clear();
    }

    /// <inheritdoc />
    public void Audit(IAuditStampFactory factory, AuditOperation operation) =>
        _audit = _audit.Apply(factory.CreateStamp(), operation);

    /// <summary>
    /// Points this user at a new external identity, such as when the identity provider's identifier for the same person
    /// changes. Nothing else about the user changes.
    /// </summary>
    public void ChangeExternalId(ExternalUserId externalId)
    {
        if (string.IsNullOrWhiteSpace(externalId.Value))
        {
            throw new ArgumentException("External ID cannot be empty.", nameof(externalId));
        }

        ExternalId = externalId;
    }

    /// <summary>
    /// Takes the email and display name the identity provider holds now. Each value is trimmed; a blank or missing one
    /// leaves the stored value as it is.
    /// </summary>
    /// <returns>Whether the email or display name changed.</returns>
    public bool UpdateProfile(string? email, string? displayName)
    {
        bool changed = false;

        if (!string.IsNullOrWhiteSpace(email) && email.Trim() != Email)
        {
            Email = email.Trim();
            changed = true;
        }

        if (!string.IsNullOrWhiteSpace(displayName) && displayName.Trim() != DisplayName)
        {
            DisplayName = displayName.Trim();
            changed = true;
        }

        return changed;
    }

    /// <summary>
    /// Whether <see cref="UpdateProfile"/> would change anything, without changing it.
    /// </summary>
    public bool DiffersFrom(string? email, string? displayName) =>
        (!string.IsNullOrWhiteSpace(email) && email.Trim() != Email)
        || (!string.IsNullOrWhiteSpace(displayName) && displayName.Trim() != DisplayName);

    /// <summary>
    /// Factory method to create a new User.
    /// </summary>
    /// <param name="externalId">The external identity provider's user identifier.</param>
    /// <param name="email">The user's email address.</param>
    /// <param name="displayName">The user's display name.</param>
    /// <param name="now">The present moment, from a <see cref="TimeProvider"/>: the user's first login and when they were provisioned.</param>
    /// <returns>A Result containing the new User or an error.</returns>
    public static Result<User, AuthError> Create(ExternalUserId externalId, string email, string displayName, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(externalId.Value))
        {
            return new InvalidUserDataError("External ID cannot be empty.");
        }

        if (string.IsNullOrWhiteSpace(email))
        {
            return new InvalidUserDataError("Email cannot be empty.");
        }

        if (string.IsNullOrWhiteSpace(displayName))
        {
            return new InvalidUserDataError("Display name cannot be empty.");
        }

        User user = new(
            id: UserId.NewId(),
            externalId: externalId,
            email: email.Trim(),
            displayName: displayName.Trim(),
            lastLoginAt: now,
            isDeleted: false,
            deletedAt: null,
            deletedBy: null);

        user.AddDomainEvent(new UserProvisionedEvent(user.Id.Value, user.Email, user.DisplayName, now));

        return user;
    }

    /// <summary>
    /// Records a login event for this user.
    /// </summary>
    /// <param name="timestamp">When the login occurred.</param>
    public void RecordLogin(DateTimeOffset timestamp)
    {
        LastLoginAt = timestamp;
        AddDomainEvent(new UserLoggedInEvent(Id, timestamp));
    }
}


