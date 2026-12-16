using CSharpFunctionalExtensions;
using Menlo.Application.Auth;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Auth.Errors;
using Menlo.Lib.Auth.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Menlo.Application.Users;

/// <summary>
/// Makes sure a <see cref="User"/> record exists for an external identity.
/// </summary>
public sealed class UserProvisioningService(
    IUserContext userContext,
    TimeProvider timeProvider,
    ILogger<UserProvisioningService> logger) : IUserProvisioningService
{
    /// <summary>
    /// Finds the user for the external id, or creates it. When none has the external id (the Entra object ID) and the
    /// <paramref name="previousExternalId"/> (the token's <c>sub</c>, which older sign-ins stored) belongs to a user, that
    /// user's external id is changed to the new one instead of creating a duplicate. Safe when two first requests race:
    /// the unique <c>ExternalId</c> index rejects the second insert and the existing row is read again.
    /// </summary>
    /// <returns>The user, or an <see cref="InvalidUserDataError"/> when the identity can't make a valid user.</returns>
    public async Task<Result<User, AuthError>> ProvisionAsync(
        string externalId,
        string email,
        string displayName,
        CancellationToken cancellationToken = default,
        string? previousExternalId = null)
    {
        ExternalUserId normalizedExternalId = new(externalId);

        User? existingUser = await FindAsync(normalizedExternalId, cancellationToken);
        if (existingUser is not null)
        {
            return existingUser;
        }

        if (!string.IsNullOrWhiteSpace(previousExternalId) && previousExternalId != externalId)
        {
            User? moved = await MoveAsync(new ExternalUserId(previousExternalId), normalizedExternalId, cancellationToken);
            if (moved is not null)
            {
                return moved;
            }
        }

        Result<User, AuthError> userResult = User.Create(normalizedExternalId, email, displayName, timeProvider.GetUtcNow());
        if (userResult.IsFailure)
        {
            return userResult.Error;
        }

        User newUser = userResult.Value;

        userContext.Users.Add(newUser);
        try
        {
            await userContext.SaveChangesAsync(cancellationToken);
            return newUser;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            userContext.Users.Entry(newUser).State = EntityState.Detached;
            User? winner = await FindAsync(normalizedExternalId, cancellationToken);
            return winner ?? throw new InvalidOperationException("User vanished after a unique violation.", ex);
        }
    }

    /// <summary>
    /// Records a sign-in on the user: sets <see cref="User.LastLoginAt"/> to the clock's time and raises
    /// <see cref="Menlo.Lib.Users.Events.UserLoggedInEvent"/>. Call it once per sign-in, not when a session is revalidated. Does nothing when the user no longer exists.
    /// </summary>
    public async Task RecordLoginAsync(UserId userId, CancellationToken cancellationToken = default)
    {
        User? user = await userContext.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return;
        }

        user.RecordLogin(timeProvider.GetUtcNow());
        await userContext.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Applies an email and display name from Entra ID to the user, through <see cref="User.UpdateProfile"/>. Saves only
    /// when something changed. Does nothing when the user no longer exists.
    /// </summary>
    /// <returns>Whether the user changed.</returns>
    public async Task<bool> UpdateProfileAsync(UserProfileUpdate update, CancellationToken cancellationToken = default)
    {
        User? user = await userContext.Users.FirstOrDefaultAsync(u => u.Id == update.UserId, cancellationToken);
        if (user is null || !user.UpdateProfile(update.Email, update.DisplayName))
        {
            return false;
        }

        await userContext.SaveChangesAsync(cancellationToken);
        logger.UpdatedProfile(user.Id.Value);
        return true;
    }

    private async Task<User?> MoveAsync(
        ExternalUserId previous,
        ExternalUserId current,
        CancellationToken cancellationToken)
    {
        User? user = await userContext.Users.FirstOrDefaultAsync(u => u.ExternalId == previous, cancellationToken);
        if (user is null)
        {
            return null;
        }

        user.ChangeExternalId(current);
        try
        {
            await userContext.SaveChangesAsync(cancellationToken);
            logger.MovedExternalId(user.Id.Value);
            return user;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            userContext.Users.Entry(user).State = EntityState.Detached;
            return await FindAsync(current, cancellationToken)
                ?? throw new InvalidOperationException("User vanished after a unique violation.", ex);
        }
    }

    private Task<User?> FindAsync(ExternalUserId externalId, CancellationToken cancellationToken) =>
        userContext.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(user => user.ExternalId == externalId, cancellationToken);
}

/// <summary>
/// Finds or creates the <see cref="User"/> for an external identity.
/// </summary>
public interface IUserProvisioningService
{
    /// <returns>The user, or an error when the identity can't make a valid user.</returns>
    Task<Result<User, AuthError>> ProvisionAsync(
        string externalId,
        string email,
        string displayName,
        CancellationToken cancellationToken = default,
        string? previousExternalId = null);
}

internal static partial class UserProvisioningLog
{
    [LoggerMessage(LogLevel.Information, "Moved user {UserId} from its sub to its Entra object ID.")]
    public static partial void MovedExternalId(this ILogger logger, Guid userId);

    [LoggerMessage(LogLevel.Information, "Updated user {UserId}'s email or display name from Entra ID.")]
    public static partial void UpdatedProfile(this ILogger logger, Guid userId);
}
