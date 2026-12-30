using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Insights;
using Menlo.Lib.Statements;
using Menlo.Lib.Statements.Enums;
using Shouldly;

namespace Menlo.Lib.Tests.Insights;

/// <summary>
/// How a year went against its plan. Every line plans the same amount in every month: a salary of R30 000, rent of
/// R10 000, food of R4 000 and fuel of R2 000, so the net of a month is R14 000.
/// </summary>
public sealed class YearVerdictTests
{
    private const int Year = 2027;

    private static readonly UserId Anna = UserId.NewId();
    private static readonly HistoryCategory Income = new(CategoryId.NewId(), "Income");
    private static readonly HistoryCategory Home = new(CategoryId.NewId(), "Home");
    private static readonly HistoryCategory Living = new(CategoryId.NewId(), "Living");
    private static readonly HistoryLine Salary = Line("Salary", Income, LineDirection.Income, 30_000);
    private static readonly HistoryLine Rent = Line("Rent", Home, LineDirection.Expense, 10_000);
    private static readonly HistoryLine Food = Line("Food", Living, LineDirection.Expense, 4_000);
    private static readonly HistoryLine Fuel = Line("Fuel", Living, LineDirection.Expense, 2_000);

    [Test]
    [Arguments(4_000, 28_000, nameof(VarianceBand.OnPlan))]
    [Arguments(4_700, 26_600, nameof(VarianceBand.OnPlan))]
    [Arguments(4_701, 26_598, nameof(VarianceBand.Worse))]
    [Arguments(6_801, 22_398, nameof(VarianceBand.WellWorse))]
    [Arguments(3_000, 30_000, nameof(VarianceBand.Better))]
    public void TheNetIsJudgedAsIncome(int food, int recorded, string band)
    {
        YearVerdict verdict = Verdict(2, [.. Month(1, food: food), .. Month(2, food: food)]);

        verdict.Planned.ShouldBe(28_000);
        verdict.Recorded.ShouldBe(recorded);
        verdict.Band.Name.ShouldBe(band);
    }

    [Test]
    public void TheEffectsAreLargestFirstAndAddUpToTheDifference()
    {
        YearVerdict verdict = Verdict(1, Month(1, salary: 28_000, food: 7_000, fuel: 1_500));

        verdict.Effects.ShouldBe([new NetEffect("Food", -3_000), new NetEffect("Salary", -2_000), new NetEffect("Fuel", 500)]);
        verdict.Effects.Sum(effect => effect.Amount).ShouldBe(verdict.Difference);
        verdict.Reasons.Select(effect => effect.Name).ShouldBe(["Food", "Salary"]);
    }

    [Test]
    public void AYearOnPlanIsExplainedInBothDirections()
    {
        YearVerdict verdict = Verdict(1, Month(1, food: 4_300, fuel: 1_500));

        verdict.Band.ShouldBe(VarianceBand.OnPlan);
        verdict.Reasons.ShouldBe([new NetEffect("Fuel", 500), new NetEffect("Food", -300)]);
    }

    [Test]
    public void APlannedLineWithNothingRecordedCountsAsNothing()
    {
        YearVerdict verdict = Verdict(1, [.. Month(1).Where(split => split.Split.LineId != Rent.Id)]);

        verdict.Recorded.ShouldBe(24_000);
        verdict.Effects.ShouldBe([new NetEffect("Rent", 10_000)]);
    }

    [Test]
    public void AMonthThatIsNotCoveredDoesNotCountEvenWithPayments()
    {
        YearVerdict verdict = Verdict(1, [.. Month(1), .. Month(2, food: 20_000)]);

        verdict.Months.ShouldBe([1]);
        verdict.Planned.ShouldBe(14_000);
        verdict.Difference.ShouldBe(0);
        verdict.Effects.ShouldBeEmpty();
    }

    [Test]
    public void ACategoryWithUnsortedPaymentsIsListedOnceInThePlaceOfItsLines()
    {
        YearVerdict verdict = Verdict(
            2,
            [.. Month(1, food: 4_500), .. Month(2), Unsorted(2, Living, 700), Unsorted(2, Living, 200, PaymentKind.Refund), Unsorted(1, Income, 50, PaymentKind.IncomePayment)]);

        verdict.Difference.ShouldBe(-950);
        verdict.Effects.ShouldBe([new NetEffect("Living", -1_000), new NetEffect("Income", 50)]);
    }

    [Test]
    public void ThePaceOfTheLastThreeCoveredMonthsGoesOnForTheRestOfTheYear()
    {
        // R4 000 behind in January, then R1 000, R2 000 and R3 000: R10 000 so far and R2 000 for each of eight months
        YearVerdict verdict = Verdict(4, [.. Month(1, food: 8_000), .. Month(2, food: 5_000), .. Month(3, food: 6_000), .. Month(4, food: 7_000)]);

        verdict.Pace.ShouldBe(-26_000);
    }

    [Test]
    public void AMonthThatWaitsForAStatementGoesAtThePaceToo()
    {
        HouseholdHistory history = History(
            [.. Month(1, food: 5_000), .. Month(2, food: 5_000), .. Month(3, food: 9_000), .. Month(4, food: 5_000)],
            Cheque(1, 2),
            Cheque(4, 4));

        YearVerdict verdict = YearVerdict.Of(history, history.Years[0]);

        verdict.Months.ShouldBe([1, 2, 4]);
        verdict.Pace.ShouldBe(-12_000);
    }

    [Test]
    public void ThereIsNoPaceWithTwoCoveredMonthsOrForAYearThatIsOver()
    {
        Verdict(2, [.. Month(1, food: 5_000), .. Month(2, food: 5_000)]).Pace.ShouldBeNull();

        YearVerdict over = Verdict(4, [.. Month(1, food: 5_000), .. Month(2), .. Month(3), .. Month(4)], new DateOnly(Year + 1, 1, 1));
        over.IsOver.ShouldBeTrue();
        over.Pace.ShouldBeNull();
    }

    [Test]
    public void OnlyAYearWithACoveredMonthHasAVerdict()
    {
        HouseholdHistory history = History([.. Month(1)]);

        history.CoveredYears.ShouldBeEmpty();
        Should.Throw<ArgumentException>(() => YearVerdict.Of(history, history.Years[0]));
    }

    [Test]
    public void MonthsWithPaymentsWaitTogetherForTheSameAccounts()
    {
        StatementDays unfinished = Cheque(4, 4) with { IsFinished = false };
        HouseholdHistory history = History([.. Month(1), .. Month(2), .. Month(3), .. Month(4), Nothing(6)], Cheque(1, 1), unfinished);

        history.Waiting(history.Years[0]).ShouldBe(
            [
                new WaitingMonths([2, 3], [new UncoveredAccount(Anna, StatementLayout.ChequeAccount, false)]),
                new WaitingMonths([4], [new UncoveredAccount(Anna, StatementLayout.ChequeAccount, true)])
            ],
            Comparer);
    }

    private static readonly IEqualityComparer<WaitingMonths> Comparer = EqualityComparer<WaitingMonths>.Create(
        (one, other) => one!.Months.SequenceEqual(other!.Months) && one.Accounts.SequenceEqual(other.Accounts));

    private static YearVerdict Verdict(int coveredTo, IReadOnlyList<MemberSplit> payments, DateOnly? currentMonth = null)
    {
        HouseholdHistory history = History(payments, Cheque(1, coveredTo));
        history = currentMonth is { } month ? history with { CurrentMonth = month } : history;

        return YearVerdict.Of(history, history.Years[0]);
    }

    private static HouseholdHistory History(IReadOnlyList<MemberSplit> payments, params StatementDays[] statements) => new(
        new DateOnly(Year, 10, 1),
        [new HistoryYear(Year, [Income, Home, Living], [Salary, Rent, Food, Fuel], MemberActuals.From(payments))],
        new StatementCoverage(statements));

    private static StatementDays Cheque(int from, int to) => new(
        Anna, StatementLayout.ChequeAccount, new DateOnly(Year, from, 1), new DateOnly(Year, to, DateTime.DaysInMonth(Year, to)), true);

    private static MemberSplit[] Month(int month, int salary = 30_000, int rent = 10_000, int food = 4_000, int fuel = 2_000) =>
    [
        Paid(month, Salary, salary, PaymentKind.IncomePayment),
        Paid(month, Rent, rent),
        Paid(month, Food, food),
        Paid(month, Fuel, fuel)
    ];

    private static MemberSplit Paid(int month, HistoryLine line, decimal amount, PaymentKind kind = PaymentKind.ExpensePayment) =>
        new(Anna, new ActualSplit(kind, month, line.Id, null, amount));

    private static MemberSplit Unsorted(int month, HistoryCategory category, decimal amount, PaymentKind kind = PaymentKind.ExpensePayment) =>
        new(Anna, new ActualSplit(kind, month, null, category.Id, amount));

    private static MemberSplit Nothing(int month) => Paid(month, Food, 0);

    private static HistoryLine Line(string name, HistoryCategory category, LineDirection direction, decimal planned) =>
        new(LineId.NewId(), name, category.Id, direction, LineType.Fixed, [.. Enumerable.Repeat(planned, PlanCalculator.MonthsInYear)]);
}
