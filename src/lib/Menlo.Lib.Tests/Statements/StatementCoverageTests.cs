using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Statements;
using Menlo.Lib.Statements.Enums;
using Shouldly;

namespace Menlo.Lib.Tests.Statements;

/// <summary>
/// Which months the household's statements cover.
/// </summary>
public sealed class StatementCoverageTests
{
    private static readonly UserId Sam = UserId.NewId();
    private static readonly UserId Alex = UserId.NewId();
    private static readonly DateOnly March = new(2026, 3, 1);

    private static StatementDays Cheque(DateOnly? from, DateOnly? to, bool finished = true, UserId? member = null) =>
        new(member ?? Sam, StatementLayout.ChequeAccount, from, to, finished);

    private static StatementDays Card(DateOnly from, DateOnly to, bool finished = true) =>
        new(Sam, StatementLayout.CreditCard, from, to, finished);

    private static DateOnly Day(int month, int day) => new(2026, month, day);

    [Test]
    public void OneStatementCoversTheMonthsItHoldsWhole()
    {
        StatementCoverage coverage = new([Cheque(Day(2, 16), Day(4, 15))]);

        coverage.Covers(March).ShouldBeTrue();
        coverage.Covers(Day(3, 31)).ShouldBeTrue();
        coverage.Covers(Day(2, 1)).ShouldBeFalse();
        coverage.Covers(Day(4, 1)).ShouldBeFalse();
    }

    [Test]
    [Arguments(15, 16, true)]
    [Arguments(20, 10, true)]
    [Arguments(31, 5, true)]
    [Arguments(15, 17, false)]
    public void StatementsThatMeetOrOverlapCoverAMonthTogether(int firstEnds, int secondStarts, bool covered)
    {
        StatementCoverage coverage = new([Cheque(Day(3, secondStarts), Day(4, 15)), Cheque(Day(2, 16), Day(3, firstEnds))]);

        coverage.Covers(March).ShouldBe(covered);
    }

    [Test]
    public void AShortStatementInsideALongerOneTakesNothingAway()
    {
        StatementCoverage coverage = new([Cheque(Day(2, 20), Day(3, 25)), Cheque(Day(3, 1), Day(3, 5)), Cheque(Day(3, 26), Day(3, 31))]);

        coverage.Covers(March).ShouldBeTrue();
    }

    [Test]
    public void EveryAccountImportedBeforeHasToCoverTheMonth()
    {
        StatementCoverage coverage = new(
        [
            Cheque(Day(3, 1), Day(3, 31)),
            Cheque(Day(1, 1), Day(1, 31), member: Alex),
            Card(Day(3, 1), Day(3, 31), finished: false)
        ]);

        coverage.Covers(March).ShouldBeFalse();
        coverage.Missing(March).ShouldBe(
        [
            new UncoveredAccount(Alex, StatementLayout.ChequeAccount, IsImported: false),
            new UncoveredAccount(Sam, StatementLayout.CreditCard, IsImported: true)
        ]);
    }

    [Test]
    public void AStatementWhoseDaysAreNotKnownCoversNothing()
    {
        StatementCoverage coverage = new([Cheque(null, null)]);

        coverage.Covers(March).ShouldBeFalse();
        coverage.Missing(March).ShouldBe([new UncoveredAccount(Sam, StatementLayout.ChequeAccount, IsImported: false)]);
    }

    [Test]
    public void NoMonthIsCoveredWhileNothingIsImported()
    {
        StatementCoverage coverage = new([]);

        coverage.Covers(March).ShouldBeFalse();
        coverage.Missing(March).ShouldBeEmpty();
    }
}
