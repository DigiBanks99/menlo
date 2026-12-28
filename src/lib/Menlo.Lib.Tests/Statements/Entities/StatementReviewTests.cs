using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Statements.Entities;
using Menlo.Lib.Statements.Enums;
using Menlo.Lib.Statements.Errors;
using Menlo.Lib.Statements.ValueObjects;
using Shouldly;

namespace Menlo.Lib.Tests.Statements.Entities;

/// <summary>
/// Deciding a statement's rows: choosing, confirming, and setting aside what another statement already holds.
/// </summary>
public sealed class StatementReviewTests
{
    private static readonly LineId Groceries = LineId.NewId();
    private static readonly StatementPeriod Period = StatementPeriod.Create(new DateOnly(2026, 11, 16), new DateOnly(2026, 12, 15)).Value;

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static ReadStatementRow Fare(StatementDirection direction = StatementDirection.MoneyOut) =>
        new ReadStatementRow.Read(new MonthAndDay(11, 20), "Bus Fare 12", Rand(45m), direction, null);

    private static ReadStatementRow Unread { get; } = new ReadStatementRow.Unread("smudge");

    private static Statement Import(params ReadStatementRow[] rows) => Import(Period, rows);

    private static Statement Import(StatementPeriod? period, params ReadStatementRow[] rows) => Statement.Import(
        UserId.NewId(), StatementLayout.CreditCard, period, rows, UserId.NewId(), new DateTimeOffset(2026, 12, 16, 9, 30, 0, TimeSpan.Zero)).Value;

    private static StatementRowChoice.Payment OnGroceries(params decimal[] amounts) =>
        new(PaymentKind.ExpensePayment, "Fares", [.. amounts.Select(amount => new StatementRowTarget(Groceries, null, Rand(amount)))]);

    private static Dictionary<AlikeRows, int> Held(Statement statement, int count) => new() { [statement.Rows[0].Alike!] = count };

    [Test]
    public void AStatementIsFinishedOnlyWhenEveryRowIsDecided()
    {
        Statement statement = Import(Fare(), Fare(), Fare(StatementDirection.MoneyIn), Unread);
        List<bool> finished = [statement.IsFinished];

        statement.ConfirmPayment(1, OnGroceries(45m), PaymentId.NewId()).IsSuccess.ShouldBeTrue();
        finished.Add(statement.IsFinished);
        statement.ConfirmMatch(2, OnGroceries(45m), PaymentId.NewId()).IsSuccess.ShouldBeTrue();
        finished.Add(statement.IsFinished);
        statement.ConfirmNotAPayment(3).IsSuccess.ShouldBeTrue();
        finished.Add(statement.IsFinished);
        statement.MarkSeen(4).IsSuccess.ShouldBeTrue();
        finished.Add(statement.IsFinished);

        finished.ShouldBe([false, false, false, false, true]);
    }

    [Test]
    public void AChoiceIsKeptUntilItIsConfirmed()
    {
        Statement statement = Import(Fare());
        PaymentId typed = PaymentId.NewId();
        int before = statement.Version;

        statement.Choose(1, OnGroceries(20m, 25m)).IsSuccess.ShouldBeTrue();
        StatementRowChoice.Payment split = statement.Rows[0].Choice.ShouldBeOfType<StatementRowChoice.Payment>();
        statement.Choose(1, OnGroceries(45m)).IsSuccess.ShouldBeTrue();
        StatementRowChoice.Payment whole = statement.Rows[0].Choice.ShouldBeOfType<StatementRowChoice.Payment>();
        statement.Choose(1, new StatementRowChoice.SameAs(typed)).IsSuccess.ShouldBeTrue();
        StatementRowChoice? same = statement.Rows[0].Choice;
        statement.Choose(1, new StatementRowChoice.NotAPayment()).IsSuccess.ShouldBeTrue();

        split.Splits.Select(target => target.Amount.Amount).ShouldBe([20m, 25m]);
        split.Note.ShouldBe("Fares");
        whole.Splits.Single().ShouldBe(new StatementRowTarget(Groceries, null, Rand(45m)));
        same.ShouldBe(new StatementRowChoice.SameAs(typed));
        statement.Rows[0].ShouldSatisfyAllConditions(
            row => row.Choice.ShouldBe(new StatementRowChoice.NotAPayment()),
            row => row.Splits.ShouldBeEmpty(),
            row => row.PaymentId.ShouldBeNull(),
            row => row.IsDecided.ShouldBeFalse());
        statement.Version.ShouldBe(before + 4);
    }

    [Test]
    public void AConfirmedRowKeepsWhatItIsAndCannotBeChanged()
    {
        Statement statement = Import(Fare());
        PaymentId payment = PaymentId.NewId();
        statement.ConfirmPayment(1, OnGroceries(45m), payment);
        int version = statement.Version;

        UnitResult<StatementError> chosen = statement.Choose(1, new StatementRowChoice.NotAPayment());
        UnitResult<StatementError> confirmed = statement.ConfirmNotAPayment(1);

        chosen.Error.ShouldBeOfType<StatementRowDecidedError>();
        confirmed.Error.ShouldBeOfType<StatementRowDecidedError>();
        statement.Version.ShouldBe(version);
        statement.CanBeDiscarded.ShouldBeFalse();
        statement.Rows[0].ShouldSatisfyAllConditions(
            row => row.Decision.ShouldBe(StatementRowDecision.Payment),
            row => row.Choice.ShouldBeNull(),
            row => row.PaymentId.ShouldBe(payment),
            row => row.Payment!.Splits.Single().LineId.ShouldBe(Groceries));
    }

    [Test]
    public void ARowIsRefusedAChoiceThatDoesNotFitIt()
    {
        Statement statement = Import(Fare(), Unread);
        Statement undated = Import(period: null, Fare());

        statement.Choose(1, OnGroceries(45m) with { Kind = PaymentKind.Refund }).Error.ShouldBeOfType<StatementRowKindError>();
        statement.Choose(2, new StatementRowChoice.NotAPayment()).Error.ShouldBeOfType<StatementRowDecidedError>();
        statement.Choose(3, new StatementRowChoice.NotAPayment()).Error.ShouldBeOfType<StatementRowNotFoundError>().Position.ShouldBe(3);
        statement.MarkSeen(1).Error.ShouldBeOfType<StatementRowDecidedError>();
        undated.Choose(1, new StatementRowChoice.NotAPayment()).Error.ShouldBeOfType<StatementHasNoDaysError>();
    }

    [Test]
    public void OnlyTheRowsNoOtherStatementHoldsAreOffered()
    {
        Statement statement = Import(Fare(), Fare(), Fare(), Fare(StatementDirection.MoneyIn));

        statement.SetAsideImported(Held(statement, 2));

        statement.Rows.Select(row => row.Decision).ShouldBe(
        [
            StatementRowDecision.AlreadyImported,
            StatementRowDecision.AlreadyImported,
            StatementRowDecision.Undecided,
            StatementRowDecision.Undecided
        ]);
        statement.CanBeDiscarded.ShouldBeTrue();
    }

    [Test]
    public void TwoEqualRowsOnOneDayAreBothOffered()
    {
        Statement statement = Import(Fare(), Fare());

        statement.SetAsideImported(new Dictionary<AlikeRows, int>());

        statement.Rows.ShouldAllBe(row => !row.IsDecided);
    }

    [Test]
    public void ARowIsOfferedAgainWhenNothingHoldsItAnyMore()
    {
        Statement statement = Import(Fare());
        statement.SetAsideImported(Held(statement, 1));
        bool finished = statement.IsFinished;

        statement.SetAsideImported(new Dictionary<AlikeRows, int>());

        finished.ShouldBeTrue();
        statement.IsFinished.ShouldBeFalse();
    }

    [Test]
    public void ARowTheMemberLookedAtIsTheLastToBeSetAsideAndAConfirmedOneNeverIs()
    {
        Statement statement = Import(Fare(), Fare(), Fare());
        statement.ConfirmPayment(1, OnGroceries(45m), PaymentId.NewId());
        statement.Choose(2, OnGroceries(45m));

        statement.SetAsideImported(Held(statement, 1));

        statement.Rows.Select(row => row.Decision).ShouldBe(
            [StatementRowDecision.Payment, StatementRowDecision.Undecided, StatementRowDecision.AlreadyImported]);
    }

    [Test]
    public void ASuggestionNeverReplacesAChoice()
    {
        Statement statement = Import(Fare(), Fare(), Fare(), Fare());
        statement.Choose(2, new StatementRowChoice.NotAPayment());
        statement.ConfirmNotAPayment(3);
        int before = statement.Version;

        statement.Suggest(new Dictionary<int, LineId?> { [1] = Groceries, [2] = Groceries, [3] = Groceries, [4] = null });
        LineId?[] suggested = [.. statement.Rows.Select(row => row.SuggestedLineId)];
        int after = statement.Version;
        statement.Choose(1, OnGroceries(45m));

        suggested.ShouldBe([Groceries, null, null, null]);
        statement.Rows.ShouldAllBe(row => row.WasAskedAbout);
        after.ShouldBe(before, "a member's save meanwhile still goes through");
        statement.Rows[0].SuggestedLineId.ShouldBeNull("the member chose it");
    }

    [Test]
    public void TwoTimeoutsInARowEndTheSuggestions()
    {
        Statement statement = Import(Fare());
        List<StatementSuggestions> states = [statement.Suggestions];

        statement.TimeOutSuggesting();
        states.Add(statement.Suggestions);
        statement.Suggest(new Dictionary<int, LineId?>());
        statement.TimeOutSuggesting();
        states.Add(statement.Suggestions);
        statement.TimeOutSuggesting();
        states.Add(statement.Suggestions);

        states.ShouldBe([StatementSuggestions.Waiting, StatementSuggestions.Waiting, StatementSuggestions.Waiting, StatementSuggestions.Failed]);
    }

    [Test]
    public void RowsOfferedAgainAreAskedAbout()
    {
        Statement statement = Import(Fare(), Fare());
        statement.SetAsideImported(Held(statement, 2));
        statement.FinishSuggesting();

        statement.OfferAgain(Held(statement, 2));
        StatementSuggestions stillHeld = statement.Suggestions;
        statement.OfferAgain(Held(statement, 1));

        stillHeld.ShouldBe(StatementSuggestions.Done);
        statement.Suggestions.ShouldBe(StatementSuggestions.Waiting);
        statement.Rows.Count(row => row.IsDecided).ShouldBe(1);
    }
}
