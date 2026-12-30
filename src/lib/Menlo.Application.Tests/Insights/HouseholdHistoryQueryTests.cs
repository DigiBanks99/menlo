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
    public async Task ALineKnowsWhatChangedItsPlan()
    {
        User anna = Member("Anna");
        BudgetAggregate budget = BudgetAggregate.Create(fixture.TakeYears()).Value;
        DateOnly january = new(budget.Year, 1, 1);
        Category home = budget.AddCategory("Home", parentId: null).Value;
        Line water = budget.AddLine(
            new NewLine(home.Id, "Water", LineDirection.Expense, LineType.Fixed, [new Payer(anna.Id, 100)], Beneficiary.Household),
            new HashSet<UserId> { anna.Id },
            new HashSet<BeneficiaryTagId>()).Value;
        Trigger let = budget.AddTrigger("Cottage is let", 4, january).Value;
        Trigger expected = budget.AddTrigger("Pool is built", 5, january).Value;
        budget.Commit(2, [new LineAmount(water.Id, Rand(1_000m))], january).IsSuccess.ShouldBeTrue();
        budget.AddYearlyChange(water.Id, 7, 7m, null, january).IsSuccess.ShouldBeTrue();
        budget.AddYearlyChange(water.Id, 9, -2m, null, january).IsSuccess.ShouldBeTrue();
        budget.AddConditionalChange(water.Id, let.Id, null, Rand(300m), january).IsSuccess.ShouldBeTrue();
        budget.AddConditionalChange(water.Id, expected.Id, 10m, null, january).IsSuccess.ShouldBeTrue();
        budget.RealizeTrigger(let.Id).IsSuccess.ShouldBeTrue();

        await SaveAsync([anna], budget);

        using IServiceScope scope = fixture.Services.CreateScope();
        HouseholdHistory history = await scope.ServiceProvider.GetRequiredService<HouseholdHistoryQuery>().ReadAsync(Cancellation);

        HistoryLine line = history.Years.Single(year => year.Year == budget.Year).Lines.ShouldHaveSingleItem();
        line.KnownRises.ShouldBe([new KnownChange(7, 7m, null), new KnownChange(4, null, 300m, "Cottage is let")], ignoreOrder: true);
        line.KnownChanges.ShouldBe([.. line.KnownRises, new KnownChange(9, -2m, null)], ignoreOrder: true);
        line.TypedAmounts.ShouldContain(new TypedAmount(2, 1_000m));
        line.Baseline.ShouldBe([0m, 1_000m, 1_000m, 1_300m, 1_300m, 1_300m, 1_370m, 1_370m, 1_348.6m, 1_348.6m, 1_348.6m, 1_348.6m]);
        history.Members[anna.Id].ShouldBe("Anna");
    }

    [Test]
    public async Task ItKnowsWhoPlannedAnIncomeAndWhatWasPaidWithoutALine()
    {
        User anna = Member("Anna");
        User ben = Member("Ben");
        BudgetAggregate budget = BudgetAggregate.Create(fixture.TakeYears()).Value;
        DateOnly january = new(budget.Year, 1, 1);
        Category food = budget.AddCategory("Food", parentId: null).Value;
        Category treats = budget.AddCategory("Treats", food.Id).Value;
        Category income = budget.AddCategory("Income", parentId: null).Value;
        HashSet<UserId> members = [anna.Id, ben.Id];
        Line sweets = budget.AddLine(
            new NewLine(treats.Id, "Sweets", LineDirection.Expense, LineType.Variable, [new Payer(anna.Id, 100)], Beneficiary.Household, CanBeCut: true),
            members,
            new HashSet<BeneficiaryTagId>()).Value;
        Line business = budget.AddLine(
            new NewLine(income.Id, "Business", LineDirection.Income, LineType.Fixed, [new Payer(anna.Id, 75), new Payer(ben.Id, 25)], Beneficiary.Household),
            members,
            new HashSet<BeneficiaryTagId>()).Value;
        budget.Override(business.Id, 3, Rand(1_000m), january).IsSuccess.ShouldBeTrue();

        await SaveAsync(
            [anna, ben],
            budget,
            Paid(PaymentKind.ExpensePayment, 4, "Corner shop", new NewPaymentSplit(null, treats.Id, Rand(80m)), new NewPaymentSplit(sweets.Id, null, Rand(20m))),
            Paid(PaymentKind.Refund, 9, "Corner shop", new NewPaymentSplit(null, treats.Id, Rand(30m))),
            Paid(PaymentKind.ExpensePayment, 12, null, new NewPaymentSplit(null, treats.Id, Rand(10m))),
            Paid(PaymentKind.IncomePayment, 15, "Client", new NewPaymentSplit(null, income.Id, Rand(500m))));

        using IServiceScope scope = fixture.Services.CreateScope();
        HouseholdHistory history = await scope.ServiceProvider.GetRequiredService<HouseholdHistoryQuery>().ReadAsync(Cancellation);
        HistoryYear year = history.Years.Single(year => year.Year == budget.Year);

        year.Categories.Select(category => category.FullName).ShouldBe(["Food", "Food / Treats", "Income"], ignoreOrder: true);
        year.UnsortedCosts.ShouldBe(
            [new UnsortedCost(3, 4, treats.Id, "Corner shop", 80m), new UnsortedCost(3, 9, treats.Id, "Corner shop", -30m)],
            ignoreOrder: true);
        year.Lines.Single(line => line.Id == sweets.Id).ShouldSatisfyAllConditions(
            line => line.CanBeCut.ShouldBeTrue(),
            line => line.PlannedByMember.ShouldBeEmpty());
        year.Lines.Single(line => line.Id == business.Id).ShouldSatisfyAllConditions(
            line => line.CanBeCut.ShouldBeFalse(),
            line => line.PlannedByMember[anna.Id][2].ShouldBe(750m),
            line => line.PlannedByMember[ben.Id][2].ShouldBe(250m),
            line => line.PlannedByMember[ben.Id][3].ShouldBe(0m));

        Payment Paid(PaymentKind kind, int day, string? note, params NewPaymentSplit[] splits) => Payment.Record(
            budget,
            new NewPayment(kind, new DateOnly(budget.Year, 3, day), Rand(splits.Sum(split => split.Amount.Amount)), anna.Id, note, splits)).Value;
    }

    private static User Member(string name) =>
        User.Create(new ExternalUserId($"external-{Guid.NewGuid():N}"), $"test-{Guid.NewGuid():N}@menlo.app", name, TestClock.Start).Value;

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private async Task SaveAsync(IEnumerable<User> members, BudgetAggregate budget, params IEnumerable<Payment> payments)
    {
        using IServiceScope saving = fixture.Services.CreateScope();
        IUserContext users = saving.ServiceProvider.GetRequiredService<IUserContext>();
        users.Users.AddRange(members);
        await users.SaveChangesAsync(Cancellation);
        IBudgetContext context = saving.ServiceProvider.GetRequiredService<IBudgetContext>();
        context.Budgets.Add(budget);
        await context.SaveChangesAsync(Cancellation);
        context.Payments.AddRange(payments);
        await context.SaveChangesAsync(Cancellation);
    }
}
