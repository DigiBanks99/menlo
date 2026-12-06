using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget;

/// <summary>
/// What the rules pass finds in a year: a finding for each trigger, from the same judgements the month table shows.
/// </summary>
public sealed class RulesPassTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly DateOnly January = new(2027, 1, 1);
    private static readonly DateOnly June = new(2027, 6, 1);

    [Test]
    public void AVariableLineRedOnItsLastThreeMonthsIsOverTrend()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From([Spend(3, home.Food, 3100), Spend(4, home.Food, 3100), Spend(5, home.Food, 3100)]);

        Finding finding = RulesPass.Run(2027, June, home.Budget.Lines, actuals).ShouldHaveSingleItem();

        finding.ShouldSatisfyAllConditions(
            f => f.LineId.ShouldBe(home.Food.Id),
            f => f.Trigger.ShouldBe(SuggestionTrigger.VariableOverTrend),
            f => f.Band.ShouldBe(VarianceBand.WellWorse),
            f => f.Reason.ShouldBe("Food came to R9 300 over the last 3 months against R7 500 allowed: R1 800 over."));
    }

    [Test]
    public void AVariableLineWellBelowItsAllowanceIsUnderTrend()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From([Spend(3, home.Food, 1000), Spend(4, home.Food, 1000), Spend(5, home.Food, 1000)]);

        Finding finding = RulesPass.Run(2027, June, home.Budget.Lines, actuals).ShouldHaveSingleItem();

        finding.Trigger.ShouldBe(SuggestionTrigger.VariableUnderTrend);
        finding.Band.ShouldBe(VarianceBand.Better);
        finding.Reason.ShouldContain("R4 500 under");
    }

    [Test]
    public void AVariableLineOnPlanOrWithNothingRecordedHasNoFinding()
    {
        Home home = SetUp();

        RulesPass.Run(2027, June, home.Budget.Lines, Actuals.None).ShouldBeEmpty();
        RulesPass.Run(2027, June, home.Budget.Lines, Actuals.From([Spend(5, home.Food, 2550)])).ShouldBeEmpty();
    }

    [Test]
    public void TheCurrentMonthIsNotJudgedUntilItEnds()
    {
        Home home = SetUp();

        RulesPass.Run(2027, June, home.Budget.Lines, Actuals.From([Spend(6, home.Food, 9000)])).ShouldBeEmpty();
    }

    [Test]
    public void AProvisionOverItsAnnualAmountGoesOver()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From([Spend(2, home.Insurance, 7000), Spend(4, home.Insurance, 6000)]);

        Finding finding = RulesPass.Run(2027, June, home.Budget.Lines, actuals).ShouldHaveSingleItem();

        finding.ShouldSatisfyAllConditions(
            f => f.LineId.ShouldBe(home.Insurance.Id),
            f => f.Trigger.ShouldBe(SuggestionTrigger.ProvisionOver),
            f => f.Band.ShouldBe(VarianceBand.Worse),
            f => f.Reason.ShouldBe("Insurance has used R13 000 against its annual R12 000: R1 000 over."));
    }

    [Test]
    public void AProvisionStillUnderItsAnnualAmountHasNoFinding()
    {
        Home home = SetUp();

        RulesPass.Run(2027, June, home.Budget.Lines, Actuals.From([Spend(2, home.Insurance, 11000)])).ShouldBeEmpty();
    }

    [Test]
    public void AFixedLinePaidAtANewAmountInTwoRecordedMonthsRunningHasChanged()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From([Spend(1, home.Rates, 1000), Spend(2, home.Rates, 1130), Spend(3, home.Rates, 1150)]);

        Finding finding = RulesPass.Run(2027, June, home.Budget.Lines, actuals).ShouldHaveSingleItem();

        finding.ShouldSatisfyAllConditions(
            f => f.LineId.ShouldBe(home.Rates.Id),
            f => f.Trigger.ShouldBe(SuggestionTrigger.FixedAmountChanged),
            f => f.Band.ShouldBe(VarianceBand.Worse),
            f => f.Reason.ShouldBe("Rates was paid R1 130 in February (planned R1 000) and R1 150 in March (planned R1 000), two recorded months running, so the amount looks changed."));
    }

    [Test]
    public void AFixedLineBackOnPlanOrPaidDifferentAmountsHasNotChanged()
    {
        Home home = SetUp();

        RulesPass.Run(2027, June, home.Budget.Lines, Actuals.From([Spend(1, home.Rates, 1130), Spend(2, home.Rates, 1130), Spend(3, home.Rates, 1000)])).ShouldBeEmpty();
        RulesPass.Run(2027, June, home.Budget.Lines, Actuals.From([Spend(2, home.Rates, 1130), Spend(3, home.Rates, 1400)])).ShouldBeEmpty();
        RulesPass.Run(2027, June, home.Budget.Lines, Actuals.From([Spend(3, home.Rates, 1130)])).ShouldBeEmpty();
    }

    [Test]
    public void AFixedLineSkipsStandInMonthsWhenLookingForTwoRunning()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From([Spend(1, home.Rates, 1130), Spend(4, home.Rates, 1130)]);

        RulesPass.Run(2027, June, home.Budget.Lines, actuals).ShouldHaveSingleItem().Trigger.ShouldBe(SuggestionTrigger.FixedAmountChanged);
    }

    [Test]
    public void AnEventLineWhoseMonthPassedWithNothingRecordedWasMissed()
    {
        Home home = SetUp();

        Finding finding = RulesPass.Run(2027, new DateOnly(2027, 9, 1), home.Budget.Lines, Actuals.None).ShouldHaveSingleItem();

        finding.ShouldSatisfyAllConditions(
            f => f.LineId.ShouldBe(home.Trip.Id),
            f => f.Trigger.ShouldBe(SuggestionTrigger.EventMissed),
            f => f.Band.ShouldBe(VarianceBand.NotKnown),
            f => f.Reason.ShouldBe("Trip has nothing recorded for August (R1 000 planned)."));
    }

    [Test]
    public void AnEventLineIsNotMissedBeforeItsMonthEndsOrOnceItIsPaid()
    {
        Home home = SetUp();

        RulesPass.Run(2027, new DateOnly(2027, 8, 1), home.Budget.Lines, Actuals.None).ShouldBeEmpty();
        RulesPass.Run(2027, new DateOnly(2027, 9, 1), home.Budget.Lines, Actuals.From([Spend(8, home.Trip, 1000)])).ShouldBeEmpty();
    }

    [Test]
    public void AnEventPaidLateWasOnlyLate()
    {
        Home home = SetUp();

        RulesPass.Run(2027, new DateOnly(2027, 10, 1), home.Budget.Lines, Actuals.From([Spend(9, home.Trip, 1000)])).ShouldBeEmpty();
    }

    [Test]
    public void ALineUnderAnUnsortedSplitHasNoFinding()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From([Spend(3, home.Food, 3000), Spend(4, home.Food, 3000), Spend(5, home.Food, 3000), Unsorted(4, home.Category, 100)]);

        RulesPass.Run(2027, June, home.Budget.Lines, actuals).ShouldBeEmpty();
    }

    [Test]
    public void AnIncomeLineGetsAFindingToo()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From([Spend(1, home.Salary, 25000), Spend(2, home.Salary, 20000), Spend(3, home.Salary, 20000)]);

        Finding finding = RulesPass.Run(2027, June, home.Budget.Lines, actuals).ShouldHaveSingleItem();

        finding.LineId.ShouldBe(home.Salary.Id);
        finding.Direction.ShouldBe(LineDirection.Income);
    }

    [Test]
    public void ANextYearHasNoFindingsAndAPastYearIsJudgedWhole()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From([Spend(10, home.Food, 3000), Spend(11, home.Food, 3000), Spend(12, home.Food, 3000)]);

        RulesPass.Run(2027, new DateOnly(2026, 12, 1), home.Budget.Lines, actuals).ShouldBeEmpty();
        RulesPass.Run(2027, new DateOnly(2028, 2, 1), home.Budget.Lines, actuals)
            .ShouldContain(f => f.Trigger == SuggestionTrigger.VariableOverTrend);
    }

    [Test]
    public void EachLineHasAtMostOneFindingForEachTrigger()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From(
        [
            Spend(1, home.Food, 3000), Spend(2, home.Food, 3000), Spend(3, home.Food, 3000), Spend(4, home.Food, 3000),
            Spend(1, home.Rates, 1200), Spend(2, home.Rates, 1200), Spend(3, home.Rates, 1200)
        ]);

        IReadOnlyList<Finding> findings = RulesPass.Run(2027, new DateOnly(2027, 9, 1), home.Budget.Lines, actuals);

        findings.Select(f => (f.LineId, f.Trigger)).Distinct().Count().ShouldBe(findings.Count);
        findings.Select(f => f.Trigger).ShouldBe(
            [SuggestionTrigger.FixedAmountChanged, SuggestionTrigger.VariableOverTrend, SuggestionTrigger.EventMissed],
            ignoreOrder: true);
    }

    private static ActualSplit Spend(int month, Line line, decimal amount) =>
        new(line.Direction == LineDirection.Income ? PaymentKind.IncomePayment : PaymentKind.ExpensePayment, month, line.Id, null, amount);

    private static ActualSplit Unsorted(int month, Category category, decimal amount) =>
        new(PaymentKind.ExpensePayment, month, null, category.Id, amount);

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static Home SetUp()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category household = budget.AddCategory("Household", null).Value;
        Category pantry = budget.AddCategory("Pantry", household.Id).Value;
        Category pay = budget.AddCategory("Pay", null).Value;

        Line Add(Category category, string name, LineDirection direction, LineType type) => budget.AddLine(
            new NewLine(category.Id, name, direction, type, [new Payer(Wilma, 100)], Beneficiary.Household),
            new HashSet<UserId> { Wilma },
            new HashSet<BeneficiaryTagId>()).Value;

        Line rates = Add(pantry, "Rates", LineDirection.Expense, LineType.Fixed);
        Line food = Add(pantry, "Food", LineDirection.Expense, LineType.Variable);
        Line insurance = Add(pantry, "Insurance", LineDirection.Expense, LineType.Provision);
        Line trip = Add(pantry, "Trip", LineDirection.Expense, LineType.Event);
        Line salary = Add(pay, "Salary", LineDirection.Income, LineType.Fixed);

        budget.Commit(
            1,
            [
                new LineAmount(rates.Id, Rand(1000)),
                new LineAmount(food.Id, Rand(2500)),
                new LineAmount(insurance.Id, Rand(1000)),
                new LineAmount(salary.Id, Rand(25000))
            ],
            January);
        budget.SetEventAmount(trip.Id, 8, Rand(1000), January);

        return new Home(budget, pantry, rates, food, insurance, trip, salary);
    }

    private sealed record Home(
        BudgetAggregate Budget,
        Category Category,
        Line Rates,
        Line Food,
        Line Insurance,
        Line Trip,
        Line Salary);
}
