using Menlo.Lib.Statements.Errors;
using Menlo.Lib.Statements.ValueObjects;
using Shouldly;

namespace Menlo.Lib.Tests.Statements.ValueObjects;

public sealed class StatementPeriodTests
{
    private static readonly StatementPeriod OverNewYear = StatementPeriod.Create(new DateOnly(2027, 12, 16), new DateOnly(2028, 1, 15)).Value;

    [Test]
    [Arguments(12, 16, 2027)]
    [Arguments(12, 31, 2027)]
    [Arguments(1, 1, 2028)]
    [Arguments(1, 15, 2028)]
    [Arguments(12, 10, 2027)]
    [Arguments(10, 3, 2027)]
    [Arguments(1, 17, 2028)]
    public void ADayTakesTheYearThatPutsItInOrNearestThePeriod(int month, int day, int year) =>
        OverNewYear.DateOf(new MonthAndDay(month, day)).ShouldBe(new DateOnly(year, month, day));

    [Test]
    public void ALeapDayOnlyFitsNearALeapYear()
    {
        OverNewYear.DateOf(new MonthAndDay(2, 29)).ShouldBe(new DateOnly(2028, 2, 29));
        StatementPeriod.Create(new DateOnly(2026, 2, 1), new DateOnly(2026, 3, 1)).Value.DateOf(new MonthAndDay(2, 29)).ShouldBeNull();
    }

    [Test]
    public void APeriodEndsAfterItStartsAndLastsAYearAtMost()
    {
        DateOnly first = new(2026, 1, 1);

        StatementPeriod.Create(first, first).IsSuccess.ShouldBeTrue();
        StatementPeriod.Create(first, first.AddDays(365)).IsSuccess.ShouldBeTrue();
        StatementPeriod.Create(first, first.AddDays(366)).Error.ShouldBeOfType<StatementPeriodTooLongError>();
        StatementPeriod.Create(first, first.AddDays(-1)).Error.ShouldBeOfType<StatementPeriodBackwardsError>();
    }
}
