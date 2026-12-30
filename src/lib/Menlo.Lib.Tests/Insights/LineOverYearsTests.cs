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
/// One line over the years, up to September 2028. What is recorded is R10 more than planned, unless a test says otherwise.
/// </summary>
public sealed class LineOverYearsTests
{
    private static readonly UserId Anna = UserId.NewId();
    private static readonly HistoryCategory Home = new(CategoryId.NewId(), "Home");

    [Test]
    public void AnyYearsIdGivesTheLineOverEveryYearWithItsLatestName()
    {
        HistoryLine first = LineOf("Net", 700);
        HistoryLine second = LineOf("Internet", 780) with { CopiedFrom = first.Id };
        HistoryLine third = LineOf("Internet", 780) with { CopiedFrom = second.Id };
        HistoryLine fourth = LineOf("Fibre", 850) with { CopiedFrom = third.Id };
        HouseholdHistory history = History(first, second, third, fourth);

        foreach (HistoryLine line in new[] { first, second, third, fourth })
        {
            LineOverYears years = LineOverYears.Of(history, line.Id).ShouldNotBeNull();

            years.Line.ShouldBe(fourth);
            years.Budget.Year.ShouldBe(2028);
            years.Months.Count.ShouldBe(3 * 12 + 9);
            years.Months[0].ShouldBe(new MonthFigures(new DateOnly(2025, 1, 1), 700, 710));
            years.Months[^1].ShouldBe(new MonthFigures(new DateOnly(2028, 9, 1), 850, 860));
        }
    }

    [Test]
    public void ALineThatNoYearHasIsNotFound() => LineOverYears.Of(History(LineOf("Internet", 780)), LineId.NewId()).ShouldBeNull();

    [Test]
    public void ALineThatEndedIsToldUpToItsLastYear()
    {
        HistoryLine line = LineOf("Gym", 500);
        HouseholdHistory history = History(line, null);

        LineOverYears years = LineOverYears.Of(history, line.Id).ShouldNotBeNull();

        years.Months.Count.ShouldBe(12);
        years.Level.ShouldBe(new LineLevel(2027, 12, 510, null));
    }

    [Test]
    public void AMonthThatIsNotCoveredHasNoAmounts()
    {
        HistoryLine before = LineOf("Internet", 780);
        HistoryLine now = LineOf("Internet", 780) with { CopiedFrom = before.Id };

        LineOverYears years = LineOverYears.Of(History([before, now], missing: new DateOnly(2027, 5, 1)), now.Id).ShouldNotBeNull();

        years.Months.Where(month => month.Recorded is null).ShouldHaveSingleItem().ShouldBe(new MonthFigures(new DateOnly(2027, 5, 1), null, null));
    }

    [Test]
    public void ACoveredMonthWithNothingRecordedIsZero()
    {
        HistoryLine line = LineOf("Internet", 780);

        LineOverYears.Of(History([line], unpaid: 4), line.Id)!.Months[3].Recorded.ShouldBe(0);
    }

    [Test]
    public void WithNoCoveredMonthThereIsNothingToShow()
    {
        HistoryLine line = LineOf("Internet", 780);
        HouseholdHistory history = History(line) with { Coverage = new StatementCoverage([]) };

        LineOverYears years = LineOverYears.Of(history, line.Id).ShouldNotBeNull();

        years.Months.ShouldBeEmpty();
        years.Changes.ShouldBeEmpty();
        years.Level.ShouldBeNull();
    }

    [Test]
    public void EachKnownCauseIsNamedInItsMonth()
    {
        KnownChange yearly = new(3, 10m, null);
        KnownChange happened = new(7, null, -55m, "The router is paid off");
        TypedAmount typed = new(9, 600);
        HistoryLine before = LineOf("Internet", 500);
        HistoryLine now = LineOf("Internet", 500) with
        {
            CopiedFrom = before.Id,
            Baseline = [500, 500, 550, 550, 550, 550, 495, 495, 600, 600, 600, 600],
            TypedAmounts = [new TypedAmount(1, 500), typed],
            KnownChanges = [yearly, happened]
        };

        ChangesOf(before, now).ShouldBe([(3, yearly), (7, happened), (9, typed)]);
    }

    [Test]
    public void ANewAmountInJanuaryIsACauseAndACopiedOneIsNot()
    {
        HistoryLine before = LineOf("Internet", 500);

        ChangesOf(before, LineOf("Internet", 500) with { CopiedFrom = before.Id }).ShouldBeEmpty();
        ChangesOf(before, LineOf("Internet", 520) with { CopiedFrom = before.Id }).ShouldBe([(1, new TypedAmount(1, 520))]);
    }

    [Test]
    public void AYearlyChangeInJanuaryIsNotAlsoANewAmount()
    {
        KnownChange yearly = new(1, 7m, null);
        HistoryLine before = LineOf("Internet", 500);
        HistoryLine now = LineOf("Internet", 535) with { CopiedFrom = before.Id, TypedAmounts = [new TypedAmount(1, 500)], KnownChanges = [yearly] };

        ChangesOf(before, now).ShouldBe([(1, yearly)]);
    }

    [Test]
    public void AChangeWithoutAKnownCauseIsNotNamed()
    {
        HistoryLine before = LineOf("Internet", 500);
        HistoryLine now = LineOf("Internet", 500) with
        {
            CopiedFrom = before.Id,
            // One month was set to another amount
            Planned = [500, 500, 900, 500, 500, 500, 500, 500, 500, 500, 500, 500],
            Baseline = [.. Enumerable.Repeat(500m, 12)]
        };

        ChangesOf(before, now).ShouldBeEmpty();
    }

    [Test]
    public void AFixedLineIsToldByItsLatestMonthAndAVariableOneByItsAverage()
    {
        decimal[] planned = [100, 100, 100, 100, 100, 100, 100, 100, 190, 190, 190, 190];
        HistoryLine before = LineOf("Internet", 90);
        HistoryLine now = LineOf("Internet", 100) with { CopiedFrom = before.Id, Planned = planned };

        LineLevel latest = LineOverYears.Of(History(before, now), now.Id)!.Level.ShouldNotBeNull();
        LineLevel average = LineOverYears.Of(History(before with { Type = LineType.Variable }, now with { Type = LineType.Variable }), now.Id)!.Level.ShouldNotBeNull();

        latest.ShouldBe(new LineLevel(2028, 9, 200, 100));
        latest.ChangePercent.ShouldBe(100);
        average.ShouldBe(new LineLevel(2028, null, 120, 100));
        average.ChangePercent.ShouldBe(20);
    }

    private static IEnumerable<(int Month, object Cause)> ChangesOf(HistoryLine before, HistoryLine now) =>
        LineOverYears.Of(History(before, now), now.Id)!.Changes.Select(change => (
            change.Month.Month,
            change.Cause switch { KnownChange known => (object)known, TypedAmount typed => typed }));

    private static HistoryLine LineOf(string name, decimal amount) =>
        new(LineId.NewId(), name, Home.Id, LineDirection.Expense, LineType.Fixed, [.. Enumerable.Repeat(amount, 12)])
        {
            TypedAmounts = [new TypedAmount(1, amount)]
        };

    private static HouseholdHistory History(params HistoryLine?[] lines) => History(lines, missing: null);

    // The last line is in 2028
    private static HouseholdHistory History(HistoryLine?[] lines, DateOnly? missing = null, int? unpaid = null)
    {
        int start = 2029 - lines.Length;
        DateOnly first = new(start, 1, 1);
        DateOnly last = new(2028, 9, 30);
        return new HouseholdHistory(
            new DateOnly(2028, 10, 1),
            [
                .. lines.Select((line, index) => new HistoryYear(
                    start + index,
                    [Home],
                    line is null ? [] : [line],
                    MemberActuals.From(line is null ? [] : Enumerable.Range(1, start + index == 2028 ? 9 : 12)
                        .Where(month => month != unpaid)
                        .Select(month => new MemberSplit(Anna, new ActualSplit(PaymentKind.ExpensePayment, month, line.Id, null, line.Planned[month - 1] + 10))))))
            ],
            new StatementCoverage(missing is { } gap
                ? [Days(first, gap.AddDays(-1)), Days(gap.AddMonths(1), last)]
                : [Days(first, last)]));

        static StatementDays Days(DateOnly from, DateOnly to) => new(Anna, StatementLayout.ChequeAccount, from, to, true);
    }
}
