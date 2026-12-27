using CSharpFunctionalExtensions;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Statements.Entities;
using Menlo.Lib.Statements.Enums;
using Menlo.Lib.Statements.Errors;
using Menlo.Lib.Statements.ValueObjects;
using Shouldly;

namespace Menlo.Lib.Tests.Statements.Entities;

public sealed class StatementTests
{
    private static readonly UserId Member = UserId.NewId();
    private static readonly UserId Uploader = UserId.NewId();
    private static readonly DateTimeOffset UploadedAt = new(2026, 12, 16, 9, 30, 0, TimeSpan.FromHours(2));
    private static readonly StatementPeriod Period = StatementPeriod.Create(new DateOnly(2026, 11, 16), new DateOnly(2026, 12, 15)).Value;

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static ReadStatementRow Row(decimal amount, decimal? balance, StatementDirection direction = StatementDirection.MoneyOut, MonthAndDay? day = null) =>
        new ReadStatementRow.Read(day ?? new MonthAndDay(11, 20), "Corner Shop", Rand(amount), direction, balance is { } after ? Rand(after) : null);

    private static Result<Statement, StatementError> Import(StatementPeriod? period, params ReadStatementRow[] rows) =>
        Statement.Import(Member, StatementLayout.ChequeAccount, period, rows, Uploader, UploadedAt);

    [Test]
    public void AStatementIsImported()
    {
        Statement statement = Import(Period, Row(250m, 1750m), new ReadStatementRow.Unread("smudge")).Value;

        ItShouldKnowWhoseItIsAndWhoUploadedIt();
        ItShouldNumberTheRowsAndDateThem();
        ItShouldKeepOnlyTheTextOfAnUnreadRow();

        void ItShouldKnowWhoseItIsAndWhoUploadedIt() => statement.ShouldSatisfyAllConditions(
            s => s.MemberId.ShouldBe(Member),
            s => s.UploadedBy.ShouldBe(Uploader),
            s => s.UploadedAt.ShouldBe(UploadedAt),
            s => s.FirstDay.ShouldBe(Period.FirstDay),
            s => s.LastDay.ShouldBe(Period.LastDay));

        void ItShouldNumberTheRowsAndDateThem()
        {
            statement.Rows.Select(row => row.Position).ShouldBe([1, 2]);
            statement.Rows[0].Date.ShouldBe(new DateOnly(2026, 11, 20));
        }

        void ItShouldKeepOnlyTheTextOfAnUnreadRow() => statement.Rows[1].ShouldSatisfyAllConditions(
            row => row.IsRead.ShouldBeFalse(),
            row => row.Text.ShouldBe("smudge"),
            row => row.Date.ShouldBeNull(),
            row => row.Amount.ShouldBeNull(),
            row => row.Direction.ShouldBeNull());
    }

    [Test]
    public void AStatementWithNoRowsIsRefused() => Import(Period).Error.ShouldBeOfType<NoStatementRowsError>();

    [Test]
    public void TheBalanceDecidesTheDirectionWhenItFollows()
    {
        Statement statement = Import(
            Period,
            Row(250m, 1000m),
            Row(100m, 900m),
            Row(50m, 950m, StatementDirection.MoneyIn),
            Row(200m, 1150m, StatementDirection.MoneyOut),
            Row(10m, 1000m),
            new ReadStatementRow.Unread("smudge"),
            Row(100m, 900m)).Value;

        ItShouldFollowTheBalance();
        ItShouldFlagAGapOrAMarkThatDisagrees();

        void ItShouldFollowTheBalance() => statement.Rows.Select(row => row.Direction).ShouldBe(
        [
            StatementDirection.MoneyOut,
            StatementDirection.MoneyOut,
            StatementDirection.MoneyIn,
            StatementDirection.MoneyIn,
            StatementDirection.MoneyOut,
            null,
            StatementDirection.MoneyOut
        ]);

        void ItShouldFlagAGapOrAMarkThatDisagrees() =>
            statement.Rows.Select(row => row.BalanceFollows).ShouldBe([null, true, true, false, false, null, true]);
    }

    [Test]
    public void TheDaysCoveredAreSetOnceWhenTheyCouldNotBeRead()
    {
        Statement statement = Import(null, Row(250m, null)).Value;
        DateOnly? before = statement.Rows[0].Date;

        UnitResult<StatementError> set = statement.SetPeriod(Period);
        UnitResult<StatementError> again = statement.SetPeriod(Period);

        before.ShouldBeNull();
        set.IsSuccess.ShouldBeTrue();
        statement.HasPeriod.ShouldBeTrue();
        statement.Rows[0].Date.ShouldBe(new DateOnly(2026, 11, 20));
        again.Error.ShouldBeOfType<StatementPeriodKnownError>();
    }

    [Test]
    public void DaysThatDoNotFitTheRowsAreNotUsed()
    {
        Statement statement = Import(Period, Row(250m, null, day: new MonthAndDay(2, 29))).Value;

        statement.HasPeriod.ShouldBeFalse();
        statement.SetPeriod(Period).Error.ShouldBeOfType<StatementPeriodMissesDayError>().Day.ShouldBe(new MonthAndDay(2, 29));
    }

    [Test]
    public void ALongTextIsCutShort() =>
        Import(Period, new ReadStatementRow.Unread(new string('x', 600))).Value.Rows[0].Text.Length.ShouldBe(StatementRow.MaxTextLength);
}
