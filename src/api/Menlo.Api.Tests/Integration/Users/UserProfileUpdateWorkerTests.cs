using Menlo.Api.Auth;
using Menlo.Application.Common;
using Menlo.Application.Users;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Menlo.Api.Tests.Integration.Users;

[ClassDataSource<UserPersistenceFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel("Users")]
public sealed class UserProfileUpdateWorkerTests(UserPersistenceFixture fixture)
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    [Test]
    public async Task GivenAQueuedUpdate_WhenTheWorkerRuns_TheUserTakesTheNewEmailAndName()
    {
        User user = await ProvisionAsync();
        UserProfileUpdates updates = new();
        updates.Request(user, $"  new-{user.Email}  ", $"New {user.DisplayName}").ShouldBeTrue();

        await using (await StartWorkerAsync(updates, fixture.Services.GetRequiredService<IServiceScopeFactory>()))
        {
            await WaitForAsync(user.Id, stored => stored.Email == $"new-{user.Email}");
        }

        User stored = await FindAsync(user.Id);
        stored.Email.ShouldBe($"new-{user.Email}");
        stored.DisplayName.ShouldBe($"New {user.DisplayName}");
    }

    [Test]
    public async Task GivenAnUpdateThatMatchesTheUser_WhenApplied_NothingIsSaved()
    {
        User user = await ProvisionAsync();
        DateTimeOffset? modifiedAt = (await FindAsync(user.Id)).ModifiedAt;
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));

        using IServiceScope scope = fixture.Services.CreateScope();
        bool changed = await scope.ServiceProvider
            .GetRequiredService<UserProvisioningService>()
            .UpdateProfileAsync(new UserProfileUpdate(user.Id, user.Email, " "), TestContext.Current!.Execution.CancellationToken);

        changed.ShouldBeFalse();
        (await FindAsync(user.Id)).ModifiedAt.ShouldBe(modifiedAt);
    }

    [Test]
    public async Task GivenAnUpdateForAUserWhoNoLongerExists_WhenApplied_NothingHappens()
    {
        using IServiceScope scope = fixture.Services.CreateScope();
        bool changed = await scope.ServiceProvider
            .GetRequiredService<UserProvisioningService>()
            .UpdateProfileAsync(new UserProfileUpdate(UserId.NewId(), "someone@menlo.app", "Someone"), TestContext.Current!.Execution.CancellationToken);

        changed.ShouldBeFalse();
    }

    [Test]
    public async Task GivenAnUpdateThatFails_WhenTheWorkerRuns_ItLetsItGoAndAppliesTheNextOne()
    {
        User failing = await ProvisionAsync();
        User next = await ProvisionAsync();
        UserProfileUpdates updates = new();
        updates.Request(failing, $"new-{failing.Email}", null).ShouldBeTrue();
        updates.Request(next, $"new-{next.Email}", null).ShouldBeTrue();
        FirstScopeFails scopes = new(fixture.Services.GetRequiredService<IServiceScopeFactory>());

        await using (await StartWorkerAsync(updates, scopes))
        {
            await WaitForAsync(next.Id, stored => stored.Email == $"new-{next.Email}");
        }

        (await FindAsync(failing.Id)).Email.ShouldBe(failing.Email);
    }

    [Test]
    public void GivenAFullQueue_WhenAnotherUpdateIsRequested_ItIsDroppedWithoutWaiting()
    {
        User user = User.Create(new("external"), "user@menlo.app", "User", fixture.Clock.GetUtcNow()).Value;
        UserProfileUpdates updates = new();
        for (int i = 0; i < UserProfileUpdates.Capacity; i++)
        {
            updates.Request(user, $"user-{i}@menlo.app", null).ShouldBeTrue();
        }

        updates.Request(user, "one-too-many@menlo.app", null).ShouldBeFalse();
        updates.Reader.Count.ShouldBe(UserProfileUpdates.Capacity);
    }

    private static async Task<RunningWorker> StartWorkerAsync(UserProfileUpdates updates, IServiceScopeFactory scopes)
    {
        UserProfileUpdateWorker worker = new(scopes, updates, NullLogger<UserProfileUpdateWorker>.Instance);
        await worker.StartAsync(TestContext.Current!.Execution.CancellationToken);
        return new RunningWorker(worker);
    }

    private async Task WaitForAsync(UserId userId, Func<User, bool> condition)
    {
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current!.Execution.CancellationToken);
        timeout.CancelAfter(Patience);
        while (!condition(await FindAsync(userId)))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20), timeout.Token);
        }
    }

    private async Task<User> ProvisionAsync()
    {
        string suffix = Guid.NewGuid().ToString("N");
        using IServiceScope scope = fixture.Services.CreateScope();
        return (await scope.ServiceProvider
            .GetRequiredService<UserProvisioningService>()
            .ProvisionAsync($"external-{suffix}", $"user-{suffix}@menlo.app", $"User {suffix}", TestContext.Current!.Execution.CancellationToken))
            .Value;
    }

    private async Task<User> FindAsync(UserId userId)
    {
        using IServiceScope scope = fixture.Services.CreateScope();
        MenloDbContext db = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        return await db.Users.AsNoTracking().SingleAsync(user => user.Id == userId, TestContext.Current!.Execution.CancellationToken);
    }

    private sealed class RunningWorker(UserProfileUpdateWorker worker) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await worker.StopAsync(CancellationToken.None);
            worker.Dispose();
        }
    }

    // Throws when the worker opens its first scope, as a failed update would, then behaves.
    private sealed class FirstScopeFails(IServiceScopeFactory inner) : IServiceScopeFactory
    {
        private int _created;

        public IServiceScope CreateScope() =>
            Interlocked.Increment(ref _created) == 1
                ? throw new InvalidOperationException("The database is down.")
                : inner.CreateScope();
    }
}
