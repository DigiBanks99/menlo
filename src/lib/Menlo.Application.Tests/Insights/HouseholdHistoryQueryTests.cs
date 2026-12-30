using Menlo.Application.Auth;
using Menlo.Application.Budget;
using Menlo.Application.Insights;
using Menlo.Application.Tests.Fixtures;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Auth.ValueObjects;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Insights;
using Microsoft.Extensions.DependencyInjection;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Application.Tests.Insights;

[ClassDataSource<PersistenceFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel("Persistence")]
public sealed class HouseholdHistoryQueryTests(PersistenceFixture fixture)
{
    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task ALineKnowsItsYearlyRisesAndTheTriggersThatHappenedAndRaisedIt()
    {
        User anna = User.Create(new ExternalUserId($"external-{Guid.NewGuid():N}"), $"test-{Guid.NewGuid():N}@menlo.app", "Anna", TestClock.Start).Value;
        BudgetAggregate budget = BudgetAggregate.Create(fixture.TakeYears()).Value;
        DateOnly january = new(budget.Year, 1, 1);
        Category home = budget.AddCategory("Home", parentId: null).Value;
        Line water = budget.AddLine(
            new NewLine(home.Id, "Water", LineDirection.Expense, LineType.Fixed, [new Payer(anna.Id, 100)], Beneficiary.Household),
            new HashSet<UserId> { anna.Id },
            new HashSet<BeneficiaryTagId>()).Value;
        Trigger let = budget.AddTrigger("Cottage is let", 4, january).Value;
        Trigger expected = budget.AddTrigger("Pool is built", 5, january).Value;
        budget.AddYearlyChange(water.Id, 7, 7m, null, january).IsSuccess.ShouldBeTrue();
        budget.AddYearlyChange(water.Id, 9, -2m, null, january).IsSuccess.ShouldBeTrue();
        budget.AddConditionalChange(water.Id, let.Id, null, Money.Create(300m, "ZAR").Value, january).IsSuccess.ShouldBeTrue();
        budget.AddConditionalChange(water.Id, expected.Id, 10m, null, january).IsSuccess.ShouldBeTrue();
        budget.RealizeTrigger(let.Id).IsSuccess.ShouldBeTrue();

        using (IServiceScope saving = fixture.Services.CreateScope())
        {
            IUserContext users = saving.ServiceProvider.GetRequiredService<IUserContext>();
            users.Users.Add(anna);
            await users.SaveChangesAsync(Cancellation);
            IBudgetContext context = saving.ServiceProvider.GetRequiredService<IBudgetContext>();
            context.Budgets.Add(budget);
            await context.SaveChangesAsync(Cancellation);
        }

        using IServiceScope scope = fixture.Services.CreateScope();
        HouseholdHistory history = await scope.ServiceProvider.GetRequiredService<HouseholdHistoryQuery>().ReadAsync(Cancellation);

        HistoryLine line = history.Years.Single(year => year.Year == budget.Year).Lines.ShouldHaveSingleItem();
        line.KnownRises.ShouldBe([new KnownRise(7, 7m, null), new KnownRise(4, null, 300m, "Cottage is let")], ignoreOrder: true);
        history.Members[anna.Id].ShouldBe("Anna");
    }
}
