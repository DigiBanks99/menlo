using Menlo.Application.Budget;
using Menlo.Application.Tests.Fixtures;
using Microsoft.Extensions.DependencyInjection;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Application.Tests.Budget;

/// <summary>
/// A request loads a year's budget once: the loader reuses the copy its <c>DbContext</c> tracks, and a new request starts
/// from the database.
/// </summary>
[ClassDataSource<PersistenceFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel("Persistence")]
public sealed class BudgetLoaderIntegrationTests(PersistenceFixture fixture)
{
    private static int _lastYear = Random.Shared.Next(3000, 5000);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task TheSameRequestGetsTheSameBudgetBack()
    {
        int year = await SavedBudgetAsync();
        using IServiceScope scope = fixture.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();

        BudgetAggregate? first = await context.LoadBudgetAsync(year, Cancellation);
        first!.AddCategory("Home", parentId: null).IsSuccess.ShouldBeTrue();
        BudgetAggregate? second = await context.LoadBudgetAsync(year, Cancellation);
        await context.SaveChangesAsync(Cancellation);
        BudgetAggregate? saved = await context.LoadBudgetAsync(year, Cancellation);

        ItShouldReturnTheCopyAlreadyLoadedWithItsChanges();
        ItShouldKeepReturningItAfterTheSave();

        void ItShouldReturnTheCopyAlreadyLoadedWithItsChanges() => second.ShouldBeSameAs(first);

        void ItShouldKeepReturningItAfterTheSave() => saved.ShouldSatisfyAllConditions(
            b => b.ShouldBeSameAs(first),
            b => b!.Categories.Select(c => c.Name).ShouldBe(["Home"]));
    }

    [Test]
    public async Task ANewRequestStartsFromTheDatabase()
    {
        int year = await SavedBudgetAsync();
        BudgetAggregate? firstRequest;
        using (IServiceScope scope = fixture.Services.CreateScope())
        {
            firstRequest = await scope.ServiceProvider.GetRequiredService<IBudgetContext>().LoadBudgetAsync(year, Cancellation);
        }

        using IServiceScope next = fixture.Services.CreateScope();
        IBudgetContext context = next.ServiceProvider.GetRequiredService<IBudgetContext>();
        bool loadedBefore = context.LoadedBudget(year) is not null;
        BudgetAggregate? nextRequest = await context.LoadBudgetAsync(year, Cancellation);

        loadedBefore.ShouldBeFalse();
        nextRequest.ShouldNotBeNull().ShouldNotBeSameAs(firstRequest);
    }

    [Test]
    public async Task AYearWithoutABudgetHasNone()
    {
        using IServiceScope scope = fixture.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();

        BudgetAggregate? none = await context.LoadBudgetAsync(Interlocked.Increment(ref _lastYear), Cancellation);

        none.ShouldBeNull();
    }

    private async Task<int> SavedBudgetAsync()
    {
        int year = Interlocked.Increment(ref _lastYear);
        using IServiceScope scope = fixture.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        context.Budgets.Add(BudgetAggregate.Create(year).Value);
        await context.SaveChangesAsync(Cancellation);
        return year;
    }
}
