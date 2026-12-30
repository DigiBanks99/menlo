using Menlo.DemoHousehold;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Insights;
using Menlo.Lib.Statements;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Application.Tests.DemoHousehold;

/// <summary>
/// The two made-up households: that they are the same every time, and that each scenario is in them.
/// </summary>
public sealed class MadeUpHouseholdTests
{
    public static IEnumerable<Func<DateOnly, MadeUpHousehold>> Households() => [MadeUpHousehold.Tuning, MadeUpHousehold.KeptApart];

    [Test]
    [MethodDataSource(nameof(Households))]
    public void BuildingItTwiceGivesTheSame(Func<DateOnly, MadeUpHousehold> build) =>
        Describe(build(MadeUpHousehold.TestDate)).ShouldBe(Describe(build(MadeUpHousehold.TestDate)));

    [Test]
    [MethodDataSource(nameof(Households))]
    public void EveryKindAndEveryQuietScenarioIsThere(Func<DateOnly, MadeUpHousehold> build)
    {
        MadeUpHousehold household = build(MadeUpHousehold.TestDate);

        Enum.GetValues<InsightKind>().Except(household.Expected.Select(insight => insight.Kind)).ShouldBeEmpty();
        Enum.GetValues<QuietScenario>().Except(household.Quiet.Select(quiet => quiet.Scenario)).ShouldBeEmpty();
        household.Quiet
            .Where(quiet => household.Expected.Any(insight => insight.YearsAgo == quiet.YearsAgo && insight.About == quiet.Line && insight.Kind != InsightKind.GoingWell))
            .ShouldBeEmpty();
    }

    [Test]
    [MethodDataSource(nameof(Households))]
    public void EveryExpectedInsightIsAboutSomethingInItsYear(Func<DateOnly, MadeUpHousehold> build)
    {
        MadeUpHousehold household = build(MadeUpHousehold.TestDate);

        foreach (ExpectedInsight insight in household.Expected)
        {
            string[] about = insight.Kind switch
            {
                InsightKind.CostsOutgrowIncome => [ExpectedInsight.AllCosts],
                InsightKind.NoLineForIt => [.. household.Payments.Where(payment => payment.Splits[0].LineId is null).Select(payment => payment.Note!)],
                _ => [.. BudgetOf(household, insight.YearsAgo).Lines.Select(line => line.Name)]
            };
            about.ShouldContain(insight.About);
        }

        household.Expected.Distinct().Count().ShouldBe(household.Expected.Count);
    }

    [Test]
    [MethodDataSource(nameof(Households))]
    public void EveryCompleteMonthIsCoveredExceptOne(Func<DateOnly, MadeUpHousehold> build)
    {
        MadeUpHousehold household = build(MadeUpHousehold.TestDate);
        StatementCoverage coverage = new(
            [.. household.Statements.Select(s => new StatementDays(s.MemberId, s.Layout, s.FirstDay, s.LastDay, s.IsFinished))]);
        DateOnly first = new(household.CurrentYear - 4, 1, 1);

        DateOnly uncovered = Enumerable.Range(0, (4 * 12) + 9).Select(first.AddMonths).Where(month => !coverage.Covers(month)).ShouldHaveSingleItem();

        QuietCase trap = Quiet(household, QuietScenario.UncoveredMonth);
        uncovered.Year.ShouldBe(household.CurrentYear - trap.YearsAgo);
        Recorded(household, trap.Line, uncovered).ShouldBeGreaterThan(10 * Planned(household, trap.Line, uncovered));
        household.Payments.Max(payment => payment.Date).ShouldBeLessThan(new DateOnly(2028, 10, 1));
        household.Statements.SelectMany(statement => statement.Rows).ShouldAllBe(row => row.BalanceFollows != false);
    }

    [Test]
    [MethodDataSource(nameof(Households))]
    public void WhatMustStayQuietIsWhatItSays(Func<DateOnly, MadeUpHousehold> build)
    {
        MadeUpHousehold household = build(MadeUpHousehold.TestDate);

        ItShouldHaveOneExpensiveMonth();
        ItShouldPlanTheSeason();
        ItShouldNotSwingHighInTheSameMonthTwice();
        ItShouldRiseByExactlyInflation();
        ItShouldOnlyChangeWhoPays();
        ItShouldHaveTooLittleHistory();
        ItShouldHaveNothingRecorded();

        void ItShouldHaveOneExpensiveMonth()
        {
            decimal[] months = Year(QuietScenario.OneExpensiveMonth, 0);
            months.Count(amount => amount != months.Min()).ShouldBe(1);
            months.Max().ShouldBeGreaterThan(4 * months.Min());
        }

        void ItShouldPlanTheSeason()
        {
            string line = Quiet(household, QuietScenario.PlannedSeason).Line;
            Line planned = BudgetOf(household, 0).Lines.Single(l => l.Name == line);
            planned.SeasonalVariations.ShouldHaveSingleItem();
            planned.PlannedAmounts.OrderBy(month => month.Month).Take(9).Select(month => month.Amount.Amount).ShouldBe(Year(QuietScenario.PlannedSeason, 0));
        }

        void ItShouldNotSwingHighInTheSameMonthTwice()
        {
            HashSet<int> High(int yearsAgo)
            {
                decimal[] months = Year(QuietScenario.OnlySwings, yearsAgo);
                return [.. months.Index().Where(month => month.Item > months.Average() * 1.2m).Select(month => month.Index)];
            }

            High(2).ShouldNotBeEmpty();
            High(1).ShouldNotBeEmpty();
            High(2).Intersect(High(1)).ShouldBeEmpty();
        }

        void ItShouldRiseByExactlyInflation() =>
            Year(QuietScenario.ExactlyInflation, 0)[^1]
                .ShouldBe(Year(QuietScenario.ExactlyInflation, 1)[8] * (1 + (household.Inflation[^1].Value.Percent / 100)));

        void ItShouldOnlyChangeWhoPays()
        {
            string line = Quiet(household, QuietScenario.AnotherMemberPays).Line;
            Year(QuietScenario.AnotherMemberPays, 0).ShouldBe(Year(QuietScenario.AnotherMemberPays, 1).Take(9));
            UserId before = PaymentsOn(household, line, 1).Select(payment => payment.MemberId).Distinct().ShouldHaveSingleItem();
            UserId now = PaymentsOn(household, line, 0).Select(payment => payment.MemberId).Distinct().ShouldHaveSingleItem();
            now.ShouldNotBe(before);
            BudgetOf(household, 0).Lines.Single(l => l.Name == line).PayersFor(1, BudgetOf(household, 0).TriggerMonths)
                .ShouldHaveSingleItem().UserId.ShouldBe(now);
        }

        void ItShouldHaveTooLittleHistory()
        {
            string line = Quiet(household, QuietScenario.NewLine).Line;
            Year(QuietScenario.NewLine, 0).Count(amount => amount > 0m).ShouldBe(2);
            BudgetOf(household, 1).Lines.ShouldNotContain(l => l.Name == line);
        }

        void ItShouldHaveNothingRecorded()
        {
            string line = Quiet(household, QuietScenario.PlannedNotRecorded).Line;
            Enumerable.Range(1, 9).Sum(month => Planned(household, line, new DateOnly(household.CurrentYear, month, 1))).ShouldBeGreaterThan(0m);
            PaymentsOn(household, line, 0).ShouldBeEmpty();
        }

        decimal[] Year(QuietScenario scenario, int yearsAgo) =>
        [
            .. Enumerable.Range(1, yearsAgo == 0 ? 9 : 12)
                .Select(month => Recorded(household, Quiet(household, scenario).Line, new DateOnly(household.CurrentYear - yearsAgo, month, 1)))
        ];
    }

    [Test]
    [MethodDataSource(nameof(Households))]
    public void CostsGrowFasterThanIncomeAndInflation(Func<DateOnly, MadeUpHousehold> build)
    {
        MadeUpHousehold household = build(MadeUpHousehold.TestDate);

        decimal costs = Growth(PaymentKind.ExpensePayment);
        decimal income = Growth(PaymentKind.IncomePayment);

        costs.ShouldBe(9m);
        income.ShouldBe(5m);

        decimal Growth(PaymentKind kind)
        {
            decimal Total(int year) => household.Payments
                .Where(payment => payment.Kind == kind && payment.Date.Year == year && payment.Date.Month <= 9)
                .Sum(payment => payment.Amount.Amount);

            return decimal.Round(((Total(household.CurrentYear) / Total(household.CurrentYear - 1)) - 1) * 100, 0);
        }
    }

    [Test]
    [Arguments("2027-01-01", 0)]
    [Arguments("2028-02-29", 1)]
    [Arguments("2026-12-31", 11)]
    public void ItCanBeBuiltForAnyDay(string today, int completeMonths)
    {
        foreach (Func<DateOnly, MadeUpHousehold> build in Households())
        {
            MadeUpHousehold household = build(DateOnly.Parse(today, System.Globalization.CultureInfo.InvariantCulture));

            household.Budgets.Count.ShouldBe(5);
            household.Payments.Where(payment => payment.Date.Year == household.CurrentYear).Select(payment => payment.Date.Month).Distinct().Count().ShouldBe(completeMonths);
        }
    }

    // Everything in it except the IDs, which are new each time
    private static List<string> Describe(MadeUpHousehold household)
    {
        Dictionary<LineId, string> lines = household.Budgets.SelectMany(budget => budget.Lines).ToDictionary(line => line.Id, line => line.Name);
        Dictionary<UserId, string> members = household.Members.ToDictionary(member => member.Id, member => member.DisplayName);

        return
        [
            .. household.Budgets.SelectMany(budget => budget.Lines.Select(line =>
                $"{budget.Year} {line.Name} {line.LineType} {line.Direction} {line.CanBeCut} {string.Join(' ', line.PlannedAmounts.OrderBy(month => month.Month).Select(month => $"{month.Month}={month.Amount.Amount}"))} "
                + string.Join(' ', line.PayersFor(12, budget.TriggerMonths).Select(payer => $"{members[payer.UserId]} {payer.Percent}")))),
            .. household.Payments.Select(payment =>
                $"{payment.Date:O} {payment.Kind} {payment.Amount.Amount} {members[payment.MemberId]} {payment.Note} {(payment.Splits[0].LineId is { } line ? lines[line] : "unsorted")}"),
            .. household.Statements.SelectMany(statement => statement.Rows.Select(row =>
                $"{members[statement.MemberId]} {statement.Layout} {statement.FirstDay:O} {row.Position} {row.Date:O} {row.Text} {row.Amount} {row.BalanceAfter} {row.Decision}")),
            .. household.Inflation.Select(inflation => $"{inflation.CountsFrom:O} {inflation.Value.Percent}")
        ];
    }

    private static QuietCase Quiet(MadeUpHousehold household, QuietScenario scenario) => household.Quiet.Single(quiet => quiet.Scenario == scenario);

    private static BudgetAggregate BudgetOf(MadeUpHousehold household, int yearsAgo) =>
        household.Budgets.Single(budget => budget.Year == household.CurrentYear - yearsAgo);

    private static IEnumerable<Payment> PaymentsOn(MadeUpHousehold household, string line, int yearsAgo)
    {
        LineId? id = BudgetOf(household, yearsAgo).Lines.FirstOrDefault(l => l.Name == line)?.Id;
        return household.Payments.Where(payment => id is not null && payment.Splits[0].LineId == id);
    }

    private static decimal Recorded(MadeUpHousehold household, string line, DateOnly month) =>
        PaymentsOn(household, line, household.CurrentYear - month.Year).Where(payment => payment.Date.Month == month.Month).Sum(payment => payment.Amount.Amount);

    private static decimal Planned(MadeUpHousehold household, string line, DateOnly month) =>
        BudgetOf(household, household.CurrentYear - month.Year).Lines.Single(l => l.Name == line)
            .PlannedAmounts.FirstOrDefault(planned => planned.Month == month.Month)?.Amount.Amount ?? 0m;
}
