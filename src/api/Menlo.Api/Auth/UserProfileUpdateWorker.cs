using Menlo.Application.Users;

namespace Menlo.Api.Auth;

/// <summary>
/// Applies the email and display name updates that sign-in queues on <see cref="UserProfileUpdates"/>, one at a time, each
/// in its own scope. A failed update is logged and dropped, never retried: the next sign-in queues it again.
/// </summary>
public sealed class UserProfileUpdateWorker(
    IServiceScopeFactory scopes,
    UserProfileUpdates updates,
    ILogger<UserProfileUpdateWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (UserProfileUpdate update in updates.Reader.ReadAllAsync(stoppingToken))
            {
                await ApplyAsync(update, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task ApplyAsync(UserProfileUpdate update, CancellationToken stoppingToken)
    {
        try
        {
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider
                .GetRequiredService<UserProvisioningService>()
                .UpdateProfileAsync(update, stoppingToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            logger.ProfileUpdateFailed(ex, update.UserId.Value);
        }
    }
}

internal static partial class UserProfileUpdateLog
{
    [LoggerMessage(LogLevel.Warning, "Couldn't update user {UserId}'s email or display name; the next sign-in tries again.")]
    public static partial void ProfileUpdateFailed(this ILogger logger, Exception exception, Guid userId);
}
