using Menlo.Application.Auth;
using Menlo.Application.Budget;
using Menlo.Application.Budget.EntityConfigurations;
using Menlo.Application.Tests.Fixtures;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Auth.ValueObjects;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Application.Tests.Budget;

/// <summary>
/// A budget changes as a whole: two requests that load it, change it and save it can't both win. The loser's save is
/// refused and saves nothing, whichever part of the budget each of them changed.
/// </summary>
[ClassDataSource<PersistenceFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel("Persistence")]
public sealed class BudgetConcurrencyIntegrationTests(PersistenceFixture fixture)
{
    // The database is shared by the whole test session and holds one budget per year, so each test takes years no
    // other test uses
    private static int _lastYear = Random.Shared.Next(6000, 9000);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static int UnusedYear() => Interlocked.Increment(ref _lastYear);

    [Test]
    public async Task TwoCategoriesWithTheSameNameAreAddedAtOnce()
    {
        int year = await SavedBudgetAsync();
        using BudgetSession first = await OpenAsync(year);
        using BudgetSession second = await OpenAsync(year);
        first.Budget.AddCategory("Home", parentId: null).IsSuccess.ShouldBeTrue();
        second.Budget.AddCategory("Home", parentId: null).IsSuccess.ShouldBeTrue();

        await first.SaveAsync();
        Exception? refused = await CatchAsync(second.SaveAsync);
        BudgetAggregate stored = (await LoadAsync(year))!;

        ItShouldRefuseTheSecondSave();
        ItShouldKeepOnlyTheFirstCategory();

        void ItShouldRefuseTheSecondSave() => refused.ShouldNotBeNull().ShouldSatisfyAllConditions(e => BudgetConflicts.IsConflict(e).ShouldBeTrue());

        void ItShouldKeepOnlyTheFirstCategory() => stored.Categories.Select(c => c.Name).ShouldBe(["Home"]);
    }

    [Test]
    public async Task AnotherCategoryIsAddedWhileACategoryIsAdded()
    {
        int year = await SavedBudgetAsync();
        using BudgetSession first = await OpenAsync(year);
        using BudgetSession second = await OpenAsync(year);
        first.Budget.AddCategory("Home", parentId: null).IsSuccess.ShouldBeTrue();
        second.Budget.AddCategory("School", parentId: null).IsSuccess.ShouldBeTrue();

        await first.SaveAsync();
        Exception? refused = await CatchAsync(second.SaveAsync);
        BudgetAggregate stored = (await LoadAsync(year))!;

        ItShouldRefuseTheSecondSave();
        ItShouldSaveNothingOfTheSecond();

        void ItShouldRefuseTheSecondSave() => refused.ShouldBeOfType<DbUpdateConcurrencyException>();

        void ItShouldSaveNothingOfTheSecond() => stored.Categories.Select(c => c.Name).ShouldBe(["Home"]);
    }

    [Test]
    public async Task ACategoryIsMovedUnderAnotherWhileASubcategoryIsAddedToIt()
    {
        int year = UnusedYear();
        BudgetAggregate seed = BudgetAggregate.Create(year).Value;
        Category home = seed.AddCategory("Home", parentId: null).Value;
        Category school = seed.AddCategory("School", parentId: null).Value;
        await SaveAsync(seed);
        using BudgetSession mover = await OpenAsync(year);
        using BudgetSession adder = await OpenAsync(year);
        mover.Budget.UpdateCategory(home.Id, name: null, move: true, parentId: school.Id).IsSuccess.ShouldBeTrue();
        adder.Budget.AddCategory("Rates", home.Id).IsSuccess.ShouldBeTrue();

        await mover.SaveAsync();
        Exception? refused = await CatchAsync(adder.SaveAsync);
        BudgetAggregate stored = (await LoadAsync(year))!;

        ItShouldRefuseTheSecondSave();
        ItShouldKeepTheTreeTwoLevelsDeep();

        void ItShouldRefuseTheSecondSave() => refused.ShouldNotBeNull().ShouldSatisfyAllConditions(e => BudgetConflicts.IsConflict(e).ShouldBeTrue());

        void ItShouldKeepTheTreeTwoLevelsDeep() => stored.Categories.Select(c => c.Name).ShouldBe(["Home", "School"], ignoreOrder: true);
    }

    [Test]
    public async Task ALineIsChangedWhileTheBudgetChangesUnderIt()
    {
        User wilma = await SaveUserAsync();
        int year = UnusedYear();
        BudgetAggregate seed = BudgetAggregate.Create(year).Value;
        Category water = seed.AddCategory("Water", parentId: null).Value;
        Line line = seed.AddLine(
            new NewLine(water.Id, "Municipal water", LineDirection.Expense, LineType.Variable, [new Payer(wilma.Id, 100)], Beneficiary.ForMember(wilma.Id), CanBeCut: true),
            new HashSet<UserId> { wilma.Id },
            new HashSet<BeneficiaryTagId>()).Value;
        await SaveAsync(seed);
        using BudgetSession first = await OpenAsync(year);
        using BudgetSession second = await OpenAsync(year);
        first.Budget.Commit(1, [new LineAmount(line.Id, Money.Create(300m, "ZAR").Value)], new DateOnly(year, 1, 1)).IsSuccess.ShouldBeTrue();
        second.Budget.Commit(1, [new LineAmount(line.Id, Money.Create(450m, "ZAR").Value)], new DateOnly(year, 1, 1)).IsSuccess.ShouldBeTrue();

        await first.SaveAsync();
        Exception? refused = await CatchAsync(second.SaveAsync);
        BudgetAggregate stored = (await LoadAsync(year))!;

        ItShouldRefuseTheSecondSave();
        ItShouldKeepTheFirstAmount();

        void ItShouldRefuseTheSecondSave() => refused.ShouldNotBeNull().ShouldSatisfyAllConditions(e => BudgetConflicts.IsConflict(e).ShouldBeTrue());

        void ItShouldKeepTheFirstAmount() => stored.Lines.Single().PlannedAmounts
            .Single(p => p.Month == 1).Amount.Amount.ShouldBe(300m);
    }

    [Test]
    public async Task ACategoryIsRemovedAfterTheBudgetWasChangedAndReloaded()
    {
        int year = await SavedBudgetAsync();
        using BudgetSession first = await OpenAsync(year);
        first.Budget.AddCategory("Home", parentId: null).IsSuccess.ShouldBeTrue();
        await first.SaveAsync();

        using BudgetSession second = await OpenAsync(year);
        Category home = second.Budget.Categories.Single();
        second.Budget.RemoveCategory(home.Id, hasUnsortedSplits: false).IsSuccess.ShouldBeTrue();
        await second.SaveAsync();
        BudgetAggregate stored = (await LoadAsync(year))!;

        ItShouldSaveTheChangeMadeOnAFreshBudget();

        void ItShouldSaveTheChangeMadeOnAFreshBudget() => stored.Categories.ShouldBeEmpty();
    }

    [Test]
    public async Task TheSameBudgetIsSavedAgainWithoutChanges()
    {
        int year = await SavedBudgetAsync();
        using BudgetSession first = await OpenAsync(year);
        using BudgetSession second = await OpenAsync(year);

        await first.SaveAsync();
        Exception? refused = await CatchAsync(second.SaveAsync);

        ItShouldNotTouchTheBudget();

        void ItShouldNotTouchTheBudget() => refused.ShouldBeNull();
    }

    [Test]
    public async Task TwoTagsWithTheSameNameAreSavedAtOnce()
    {
        string name = $"Sam {Guid.NewGuid():N}";
        await SaveTagAsync(name);

        Exception? refused = await CatchAsync(() => SaveTagAsync(name.ToUpperInvariant()));

        ItShouldBeRefusedByTheNameIndex();

        void ItShouldBeRefusedByTheNameIndex() => refused
            .ShouldBeOfType<DbUpdateException>()
            .InnerException.ShouldBeOfType<PostgresException>().ShouldSatisfyAllConditions(
                e => e.SqlState.ShouldBe(PostgresErrorCodes.UniqueViolation),
                e => e.ConstraintName.ShouldBe(BeneficiaryTagEntityTypeConfiguration.NameIndexName));
    }

    [Test]
    public async Task ATagIsRenamedToTheNameOfAnother()
    {
        string name = $"Kim {Guid.NewGuid():N}";
        await SaveTagAsync(name);
        BeneficiaryTag other = await SaveTagAsync($"Lee {Guid.NewGuid():N}");

        Exception? refused = await CatchAsync(async () =>
        {
            using IServiceScope scope = fixture.Services.CreateScope();
            IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
            BeneficiaryTag stored = await context.BeneficiaryTags.SingleAsync(t => t.Id == other.Id, Cancellation);
            stored.Rename(name.ToUpperInvariant()).IsSuccess.ShouldBeTrue();
            await context.SaveChangesAsync(Cancellation);
        });

        ItShouldBeRefusedByTheNameIndex();

        void ItShouldBeRefusedByTheNameIndex() => refused
            .ShouldBeOfType<DbUpdateException>()
            .InnerException.ShouldBeOfType<PostgresException>()
            .ConstraintName.ShouldBe(BeneficiaryTagEntityTypeConfiguration.NameIndexName);
    }

    private async Task<int> SavedBudgetAsync()
    {
        int year = UnusedYear();
        await SaveAsync(BudgetAggregate.Create(year).Value);
        return year;
    }

    private async Task SaveAsync(BudgetAggregate budget)
    {
        using IServiceScope scope = fixture.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        context.Budgets.Add(budget);
        await context.SaveChangesAsync(Cancellation);
    }

    // A request that has loaded the budget and not yet saved it
    private async Task<BudgetSession> OpenAsync(int year)
    {
        IServiceScope scope = fixture.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        BudgetAggregate budget = await context.Budgets.SingleAsync(b => b.Year == year, Cancellation);
        return new BudgetSession(scope, context, budget);
    }

    private async Task<BudgetAggregate?> LoadAsync(int year)
    {
        using IServiceScope scope = fixture.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        return await context.Budgets.AsNoTracking().SingleOrDefaultAsync(b => b.Year == year, Cancellation);
    }

    private async Task<BeneficiaryTag> SaveTagAsync(string name)
    {
        using IServiceScope scope = fixture.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        BeneficiaryTag tag = BeneficiaryTag.Create(name).Value;
        context.BeneficiaryTags.Add(tag);
        await context.SaveChangesAsync(Cancellation);
        return tag;
    }

    private async Task<User> SaveUserAsync()
    {
        using IServiceScope scope = fixture.Services.CreateScope();
        IUserContext context = scope.ServiceProvider.GetRequiredService<IUserContext>();
        User user = User.Create(
                new ExternalUserId($"external-{Guid.NewGuid():N}"),
                $"test-{Guid.NewGuid():N}@menlo.app",
                "Budget Test Member",
                TestClock.Start)
            .Value;
        context.Users.Add(user);
        await context.SaveChangesAsync(Cancellation);
        return user;
    }

    private static async Task<Exception?> CatchAsync(Func<Task> action)
    {
        try
        {
            await action();
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    private sealed class BudgetSession(IServiceScope scope, IBudgetContext context, BudgetAggregate budget) : IDisposable
    {
        public BudgetAggregate Budget { get; } = budget;

        public async Task SaveAsync() => await context.SaveChangesAsync(Cancellation);

        public void Dispose() => scope.Dispose();
    }
}
