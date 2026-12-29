using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Home;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Home;

/// <summary>
/// What in a budget needs the household, with the current month pinned to May.
/// </summary>
public sealed class BudgetAttentionTests
{
    private const int May = 5;

    private static readonly UserId Anna = UserId.NewId();
    private static readonly HashSet<UserId> Members = [Anna];

    private readonly BudgetAggregate _budget = BudgetAggregate.Create(2027).Value;

    [Test]
    [MethodDataSource(nameof(Levels))]
    public void ALineIsAsPressingAsItIsWorseThanPlan(VarianceBand band, TaskLevel level) => TaskJudgement.LevelOf(band).ShouldBe(level);

    public static IEnumerable<(VarianceBand Band, TaskLevel Level)> Levels() =>
    [
        (VarianceBand.WellWorse, TaskLevel.Problem),
        (VarianceBand.Worse, TaskLevel.DoSoon),
        (VarianceBand.OnPlan, TaskLevel.WhenYouHaveTime),
        (VarianceBand.Better, TaskLevel.WhenYouHaveTime),
        (VarianceBand.NotKnown, TaskLevel.WhenYouHaveTime)
    ];

    [Test]
    public void LinesWorseThanPlanAreListedTheLargestFirst()
    {
        Line food = Expense("Food", 1_000);
        Line fuel = Expense("Fuel", 1_000);
        Line water = Expense("Water", 1_000);
        Line onPlan = Expense("Gym", 1_000);
        Expense("Not paid yet", 1_000);

        BudgetAttention attention = Attention(May, Paid(food, 1_100), Paid(fuel, 1_600), Paid(water, 1_300), Paid(onPlan, 1_040));

        attention.Lines.Select(line => (line.Name, line.Judgement.Band.Name, line.Judgement.Text)).ShouldBe(
        [
            ("Fuel", "WellWorse", "R600 over this month"),
            ("Water", "Worse", "R300 over this month"),
            ("Food", "Worse", "R100 over this month")
        ]);
    }

    [Test]
    public void ALineBetterThanPlanIsNotListed()
    {
        Line food = Expense("Food", 1_000);

        Attention(May + 1, Paid(food, 200)).Lines.ShouldBeEmpty();
    }

    [Test]
    public void ALineInASubcategoryIsSeenByOpeningBothCategories()
    {
        Category car = _budget.AddCategory("Car", null).Value;
        Category running = _budget.AddCategory("Running costs", car.Id).Value;
        Line fuel = Add(running.Id, "Fuel", LineDirection.Expense, 1_000);

        LineOffPlan line = Attention(May, Paid(fuel, 1_600)).Lines.Single();

        line.Categories.ShouldBe([car.Id, running.Id]);
        line.PayslipId.ShouldBeNull();
    }

    [Test]
    public void NetPayBelowPlanIsSeenInTheCategoryOfItsPayslipsEarnings()
    {
        Payslip payslip = _budget.AddPayslip("Main job", Anna, Members).Value;
        Category pay = _budget.AddCategory("Pay", null).Value;
        Line salary = Add(pay.Id, "Salary", LineDirection.Income, 20_000, payslip.Id);

        LineOffPlan line = Attention(May + 1, new ActualSplit(PaymentKind.IncomePayment, May, payslip.NetPayLineId, null, 15_000)).Lines.Single();

        line.LineId.ShouldBe(payslip.NetPayLineId);
        line.PayslipId.ShouldBe(payslip.Id);
        line.Categories.ShouldBe([salary.CategoryId]);
        line.Judgement.Band.ShouldBe(VarianceBand.WellWorse);
    }

    [Test]
    public void ATriggerIsOverdueFromTheMonthAfterItsMonthUntilItHappened()
    {
        Trigger tenant = _budget.AddTrigger("Tenant moves in", May, MonthOf(May)).Value;
        Trigger job = _budget.AddTrigger("New job", May, MonthOf(May)).Value;
        _budget.AddTrigger("New school", May + 1, MonthOf(May));

        Attention(May).Triggers.ShouldBeEmpty();
        Attention(May + 1).Triggers.ShouldBe([new(job.Id, "New job", May), new(tenant.Id, "Tenant moves in", May)]);
        _budget.RealizeTrigger(tenant.Id);
        _budget.RealizeTrigger(job.Id);
        Attention(May + 1).Triggers.ShouldBeEmpty();
    }

    private static DateOnly MonthOf(int month) => new(2027, month, 1);

    private static ActualSplit Paid(Line line, decimal amount) => new(PaymentKind.ExpensePayment, May, line.Id, null, amount);

    private BudgetAttention Attention(int currentMonth, params ActualSplit[] splits) =>
        BudgetAttention.Of(_budget, Actuals.From(splits), MonthOf(currentMonth));

    private Line Expense(string name, decimal planned)
    {
        Category household = _budget.Categories.SingleOrDefault(category => category.Name == "Household") ?? _budget.AddCategory("Household", null).Value;
        return Add(household.Id, name, LineDirection.Expense, planned);
    }

    private Line Add(CategoryId category, string name, LineDirection direction, decimal planned, PayslipId? payslip = null)
    {
        Line line = _budget.AddLine(
            new NewLine(
                category,
                name,
                direction,
                payslip is null ? LineType.Variable : LineType.Fixed,
                [new Payer(Anna, 100)],
                Beneficiary.ForMember(Anna),
                TakesPayments: payslip is null,
                PayslipId: payslip,
                PayslipKind: payslip is null ? null : PayslipKind.Earning),
            Members,
            new HashSet<BeneficiaryTagId>()).Value;
        _budget.Commit(May, [new LineAmount(line.Id, Money.Create(planned, "ZAR").Value)], MonthOf(May)).IsSuccess.ShouldBeTrue();
        return line;
    }
}
