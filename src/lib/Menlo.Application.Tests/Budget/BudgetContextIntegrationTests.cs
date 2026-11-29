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

[ClassDataSource<PersistenceFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel("Persistence")]
public sealed class BudgetContextIntegrationTests(PersistenceFixture fixture)
{
    // The database is shared by the whole test session and holds one budget per year, so each test takes years no
    // other test uses
    private static int _lastYear = Random.Shared.Next(1000, 5000);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static int UnusedYear() => Interlocked.Increment(ref _lastYear);

    [Test]
    public async Task ABudgetIsSaved()
    {
        BudgetAggregate budget = BudgetAggregate.Create(UnusedYear()).Value;

        await SaveAsync(budget);
        BudgetAggregate? stored = await LoadAsync(budget.Year);

        ItShouldBeStoredUnderItsYear();
        ItShouldBeStampedByWhoeverSavedIt();

        void ItShouldBeStoredUnderItsYear() => stored.ShouldNotBeNull().ShouldSatisfyAllConditions(
            b => b.Id.ShouldBe(budget.Id),
            b => b.Year.ShouldBe(budget.Year));

        void ItShouldBeStampedByWhoeverSavedIt() => stored!.ShouldSatisfyAllConditions(
            b => b.CreatedBy.ShouldBe(TestAuditStampFactory.TestUserId),
            b => b.CreatedAt.ShouldNotBeNull(),
            b => b.ModifiedBy.ShouldBe(TestAuditStampFactory.TestUserId),
            b => b.ModifiedAt.ShouldNotBeNull());
    }

    [Test]
    public async Task ASecondBudgetIsSavedForTheSameYear()
    {
        int year = UnusedYear();
        await SaveAsync(BudgetAggregate.Create(year).Value);

        Exception? exception = await CatchAsync(() => SaveAsync(BudgetAggregate.Create(year).Value));

        ItShouldBeRefusedByTheYearIndex();

        void ItShouldBeRefusedByTheYearIndex() => exception
            .ShouldBeOfType<DbUpdateException>()
            .InnerException.ShouldBeOfType<PostgresException>().ShouldSatisfyAllConditions(
                e => e.SqlState.ShouldBe(PostgresErrorCodes.UniqueViolation),
                e => e.ConstraintName.ShouldBe(BudgetEntityTypeConfiguration.YearIndexName));
    }

    [Test]
    public async Task ABudgetIsSavedWithItsCategories()
    {
        BudgetAggregate budget = BudgetAggregate.Create(UnusedYear()).Value;
        Category home = budget.AddCategory("Home", parentId: null).Value;
        Category electricity = budget.AddCategory("Electricity", home.Id).Value;

        await SaveAsync(budget);
        BudgetAggregate? stored = await LoadAsync(budget.Year);

        ItShouldLoadTheCategoriesWithTheBudget();
        ItShouldKeepTheTree();
        ItShouldStampEachCategory();

        void ItShouldLoadTheCategoriesWithTheBudget() => stored.ShouldNotBeNull().Categories
            .Select(c => c.Id).ShouldBe([home.Id, electricity.Id], ignoreOrder: true);

        void ItShouldKeepTheTree() => stored!.Categories.Single(c => c.Id == electricity.Id).ShouldSatisfyAllConditions(
            c => c.Name.ShouldBe("Electricity"),
            c => c.ParentId.ShouldBe(home.Id),
            c => c.BudgetId.ShouldBe(budget.Id));

        void ItShouldStampEachCategory() => stored!.Categories.ShouldAllBe(c =>
            c.CreatedBy == TestAuditStampFactory.TestUserId && c.CreatedAt != null);
    }

    [Test]
    public async Task ACategoryIsAddedToASavedBudget()
    {
        BudgetAggregate budget = BudgetAggregate.Create(UnusedYear()).Value;
        Category home = budget.AddCategory("Home", parentId: null).Value;
        await SaveAsync(budget);

        Category school = await ChangeAsync(budget.Year, b => b.AddCategory("School", parentId: null).Value);
        Category electricity = await ChangeAsync(budget.Year, b => b.AddCategory("Electricity", home.Id).Value);
        BudgetAggregate? stored = await LoadAsync(budget.Year);

        ItShouldStoreTheNewCategories();

        void ItShouldStoreTheNewCategories() => stored.ShouldNotBeNull().Categories
            .Select(c => (c.Id, c.Name, c.ParentId))
            .ShouldBe([(home.Id, "Home", null), (school.Id, "School", null), (electricity.Id, "Electricity", home.Id)], ignoreOrder: true);
    }

    [Test]
    public async Task ALineIsSavedWithItsPayersAndBeneficiary()
    {
        User wilma = await SaveUserAsync();
        User pieter = await SaveUserAsync();
        BeneficiaryTag tag = await SaveTagAsync("Child A");
        BudgetAggregate budget = BudgetAggregate.Create(UnusedYear()).Value;
        Category water = budget.AddCategory("Water", parentId: null).Value;
        Line line = budget.AddLine(
            new NewLine(
                water.Id,
                "Municipal water",
                LineDirection.Expense,
                LineType.Provision,
                [new Payer(wilma.Id, 70), new Payer(pieter.Id, 30)],
                Beneficiary.ForTag(tag.Id),
                CanBeCut: true),
            new HashSet<UserId> { wilma.Id, pieter.Id },
            new HashSet<BeneficiaryTagId> { tag.Id }).Value;

        await SaveAsync(budget);
        BudgetAggregate? stored = await LoadAsync(budget.Year);

        ItShouldLoadTheLineWithTheBudget();
        ItShouldKeepWhatWasGiven();
        ItShouldKeepThePayers();
        ItShouldStampTheLine();

        void ItShouldLoadTheLineWithTheBudget() => stored.ShouldNotBeNull().Lines
            .ShouldHaveSingleItem().Id.ShouldBe(line.Id);

        void ItShouldKeepWhatWasGiven() => stored!.Lines.Single().ShouldSatisfyAllConditions(
            l => l.BudgetId.ShouldBe(budget.Id),
            l => l.CategoryId.ShouldBe(water.Id),
            l => l.Name.ShouldBe("Municipal water"),
            l => l.Direction.ShouldBe(LineDirection.Expense),
            l => l.LineType.ShouldBe(LineType.Provision),
            l => l.CanBeCut.ShouldBeTrue(),
            l => l.Beneficiary.ShouldBe(Beneficiary.ForTag(tag.Id)));

        void ItShouldKeepThePayers() => stored!.Lines.Single().Payers
            .ShouldBe([new Payer(wilma.Id, 70), new Payer(pieter.Id, 30)], ignoreOrder: true);

        void ItShouldStampTheLine() => stored!.Lines.Single().ShouldSatisfyAllConditions(
            l => l.CreatedBy.ShouldBe(TestAuditStampFactory.TestUserId),
            l => l.CreatedAt.ShouldNotBeNull());
    }

    [Test]
    public async Task ALineForTheHouseholdAndALineForAMemberAreSaved()
    {
        User wilma = await SaveUserAsync();
        BudgetAggregate budget = BudgetAggregate.Create(UnusedYear()).Value;
        Category home = budget.AddCategory("Home", parentId: null).Value;
        NewLine Draft(Beneficiary beneficiary) => new(
            home.Id, "Levy", LineDirection.Expense, LineType.Fixed, [new Payer(wilma.Id, 100)], beneficiary);
        HashSet<UserId> members = [wilma.Id];
        budget.AddLine(Draft(Beneficiary.Household), members, new HashSet<BeneficiaryTagId>());
        budget.AddLine(Draft(Beneficiary.ForMember(wilma.Id)), members, new HashSet<BeneficiaryTagId>());

        await SaveAsync(budget);
        BudgetAggregate? stored = await LoadAsync(budget.Year);

        ItShouldKeepEachBeneficiary();

        void ItShouldKeepEachBeneficiary() => stored.ShouldNotBeNull().Lines
            .Select(l => l.Beneficiary)
            .ShouldBe([Beneficiary.Household, Beneficiary.ForMember(wilma.Id)], ignoreOrder: true);
    }

    [Test]
    public async Task ALineIsSavedWithAPayerWhoIsNotAUser()
    {
        BudgetAggregate budget = BudgetAggregate.Create(UnusedYear()).Value;
        Category home = budget.AddCategory("Home", parentId: null).Value;
        UserId stranger = UserId.NewId();
        budget.AddLine(
            new NewLine(home.Id, "Levy", LineDirection.Expense, LineType.Fixed, [new Payer(stranger, 100)], Beneficiary.Household),
            new HashSet<UserId> { stranger },
            new HashSet<BeneficiaryTagId>());

        Exception? exception = await CatchAsync(() => SaveAsync(budget));

        ItShouldBeRefusedByTheDatabase();

        void ItShouldBeRefusedByTheDatabase() => exception
            .ShouldBeOfType<DbUpdateException>()
            .InnerException.ShouldBeOfType<PostgresException>()
            .SqlState.ShouldBe(PostgresErrorCodes.ForeignKeyViolation);
    }

    [Test]
    public async Task ATagIsSavedAndRenamed()
    {
        BeneficiaryTag tag = await SaveTagAsync("Child A");

        using (IServiceScope scope = fixture.Services.CreateScope())
        {
            IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
            BeneficiaryTag stored = await context.BeneficiaryTags.SingleAsync(t => t.Id == tag.Id, Cancellation);
            stored.Rename("Sam");
            await context.SaveChangesAsync(Cancellation);
        }

        using IServiceScope readScope = fixture.Services.CreateScope();
        BeneficiaryTag renamed = await readScope.ServiceProvider.GetRequiredService<IBudgetContext>()
            .BeneficiaryTags.AsNoTracking().SingleAsync(t => t.Id == tag.Id, Cancellation);

        ItShouldTakeTheNewName();
        ItShouldStampTheChange();

        void ItShouldTakeTheNewName() => renamed.Name.ShouldBe("Sam");

        void ItShouldStampTheChange() => renamed.ShouldSatisfyAllConditions(
            t => t.CreatedBy.ShouldBe(TestAuditStampFactory.TestUserId),
            t => t.ModifiedAt.ShouldNotBeNull());
    }

    private async Task<User> SaveUserAsync()
    {
        using IServiceScope scope = fixture.Services.CreateScope();
        IUserContext context = scope.ServiceProvider.GetRequiredService<IUserContext>();
        User user = User.Create(
                new ExternalUserId($"external-{Guid.NewGuid():N}"),
                $"test-{Guid.NewGuid():N}@menlo.app",
                "Budget Test Member")
            .Value;
        context.Users.Add(user);
        await context.SaveChangesAsync(Cancellation);
        return user;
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

    private async Task SaveAsync(BudgetAggregate budget)
    {
        using IServiceScope scope = fixture.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        context.Budgets.Add(budget);
        await context.SaveChangesAsync(Cancellation);
    }

    private async Task<T> ChangeAsync<T>(int year, Func<BudgetAggregate, T> change)
    {
        using IServiceScope scope = fixture.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        BudgetAggregate budget = await context.Budgets.SingleAsync(b => b.Year == year, Cancellation);
        T changed = change(budget);
        await context.SaveChangesAsync(Cancellation);
        return changed;
    }

    private async Task<BudgetAggregate?> LoadAsync(int year)
    {
        using IServiceScope scope = fixture.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        return await context.Budgets.AsNoTracking().SingleOrDefaultAsync(b => b.Year == year, Cancellation);
    }
}
