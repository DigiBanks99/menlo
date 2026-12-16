using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Common.ValueObjects;
using System.Threading.Channels;

namespace Menlo.Application.Users;

/// <summary>
/// An email and display name from a sign-in, to be applied to the user in the background.
/// </summary>
public sealed record UserProfileUpdate(UserId UserId, string? Email, string? DisplayName);

/// <summary>
/// The in-memory queue of profile updates that sign-in hands to the background worker, so sign-in never waits on one.
/// It is bounded and never blocks: when it is full the update is dropped, and the next sign-in sends it again. Anything
/// still queued when the process stops is lost the same way.
/// </summary>
public sealed class UserProfileUpdates
{
    /// <summary>How many updates can wait at once.</summary>
    public const int Capacity = 100;

    private readonly Channel<UserProfileUpdate> _channel = Channel.CreateBounded<UserProfileUpdate>(
        new BoundedChannelOptions(Capacity)
        {
            // TryWrite never waits: in this mode it answers false when the queue is full (DropWrite would claim success).
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true
        });

    /// <summary>The updates waiting to be applied, for the worker.</summary>
    public ChannelReader<UserProfileUpdate> Reader => _channel.Reader;

    /// <summary>
    /// Queues the sign-in's email and display name for <paramref name="user"/>, but only when they differ from what it
    /// holds. Returns straight away.
    /// </summary>
    /// <returns>Whether an update was queued: false when nothing differs or the queue is full.</returns>
    public bool Request(User user, string? email, string? displayName) =>
        user.DiffersFrom(email, displayName)
        && _channel.Writer.TryWrite(new UserProfileUpdate(user.Id, email, displayName));
}
