using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget.Entities;

/// <summary>
/// Changing who pays for a line from a month onwards, with the current month pinned to May.
/// </summary>
public sealed class BudgetPayerChangeTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly UserId Anna = UserId.NewId();
    private static readonly DateOnly May2027 = new(2027, 5, 1);
    private static readonly IReadOnlySet<UserId> Members = new HashSet<UserId> { Wilma, Anna };

    [Test]
    public void ASplitFromAMonthStandsFromThatMonthAndEarlierMonthsKeepWhoPaidThen()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();

        Result<IReadOnlyList<Payer>, BudgetError> result = budget.SetPayers(
            water.Id, 7, [new Payer(Wilma, 60), new Payer(Anna, 40)], May2027, Members);

        ItShouldAnswerWithTheNewSplit();
        ItShouldKeepTheOldPayersBeforeIt();
        ItShouldSplitFromThatMonthOnwards();
        ItShouldAnnounceIt();

        void ItShouldAnswerWithTheNewSplit() => result.Value.ShouldBe([new Payer(Wilma, 60), new Payer(Anna, 40)], ignoreOrder: true);

        void ItShouldKeepTheOldPayersBeforeIt() => Enumerable.Range(1, 6).ShouldAllBe(m => water.PayersFor(m, new Dictionary<TriggerId, int>()).SequenceEqual(new[] { new Payer(Wilma, 100) }));

        void ItShouldSplitFromThatMonthOnwards() => Enumerable.Range(7, 6)
            .ShouldAllBe(m => water.PayersFor(m, new Dictionary<TriggerId, int>()).Count == 2 && water.PayersFor(m, new Dictionary<TriggerId, int>()).Single(p => p.UserId == Anna).Percent == 40);

        void ItShouldAnnounceIt() => budget.DomainEvents.OfType<LinePayersChangedEvent>().ShouldHaveSingleItem()
            .ShouldSatisfyAllConditions(e => e.LineId.ShouldBe(water.Id), e => e.FromMonth.ShouldBe(7));
    }

    [Test]
    public void ALaterChangeReplacesAnEarlierOneFromItsMonthAndASecondInTheSameMonthReplacesTheFirst()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.SetPayers(water.Id, 6, [new Payer(Anna, 100)], May2027, Members);
        budget.SetPayers(water.Id, 9, [new Payer(Wilma, 50), new Payer(Anna, 50)], May2027, Members);
        budget.SetPayers(water.Id, 9, [new Payer(Wilma, 100)], May2027, Members);

        Enumerable.Range(1, 12).Select(m => water.PayersFor(m, new Dictionary<TriggerId, int>()).Single())
            .ShouldBe([
                new Payer(Wilma, 100), new Payer(Wilma, 100), new Payer(Wilma, 100), new Payer(Wilma, 100), new Payer(Wilma, 100),
                new Payer(Anna, 100), new Payer(Anna, 100), new Payer(Anna, 100),
                new Payer(Wilma, 100), new Payer(Wilma, 100), new Payer(Wilma, 100), new Payer(Wilma, 100)]);
        water.PayerChanges.Count.ShouldBe(2);
    }

    [Test]
    public void AFrozenMonthIsRefusedAndNothingChanges()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();

        Result<IReadOnlyList<Payer>, BudgetError> result = budget.SetPayers(water.Id, 4, [new Payer(Anna, 100)], May2027, Members);

        result.Error.ShouldBeOfType<PayerChangeMonthFrozenError>();
        water.PayerChanges.ShouldBeEmpty();
        budget.DomainEvents.ShouldBeEmpty();
    }

    [Test]
    [Arguments(0)]
    [Arguments(13)]
    public void AMonthThatIsNotAMonthOfTheYearIsRefused(int month) =>
        BudgetWithLine().Budget.SetPayers(BudgetWithLine().Line.Id, month, [new Payer(Anna, 100)], May2027, Members)
            .Error.ShouldBeOfType<InvalidMonthError>();

    [Test]
    public void PayersThatAreWrongAreRefused()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();

        budget.SetPayers(water.Id, 6, [], May2027, Members).Error.ShouldBeOfType<InvalidPayersError>();
        budget.SetPayers(water.Id, 6, [new Payer(Wilma, 60), new Payer(Anna, 30)], May2027, Members).Error.ShouldBeOfType<InvalidPayersError>();
        budget.SetPayers(water.Id, 6, [new Payer(Wilma, 50), new Payer(Wilma, 50)], May2027, Members).Error.ShouldBeOfType<InvalidPayersError>();
        water.PayerChanges.ShouldBeEmpty();
    }

    [Test]
    public void APayerWhoHasNotSignedInIsRefused()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();

        Result<IReadOnlyList<Payer>, BudgetError> result = budget.SetPayers(
            water.Id, 6, [new Payer(UserId.NewId(), 100)], May2027, Members);

        result.Error.ShouldBeOfType<PayerNotAMemberError>();
        water.PayerChanges.ShouldBeEmpty();
    }

    [Test]
    public void ALineTheBudgetDoesNotHaveIsRefused() =>
        BudgetWithLine().Budget.SetPayers(LineId.NewId(), 6, [new Payer(Anna, 100)], May2027, Members)
            .Error.ShouldBeOfType<LineNotFoundError>();

    [Test]
    public void YearCopyKeepsTheSplitTheLineEndsTheYearWith()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.SetPayers(water.Id, 6, [new Payer(Wilma, 50), new Payer(Anna, 50)], May2027, Members);
        budget.SetPayers(water.Id, 10, [new Payer(Anna, 100)], May2027, Members);

        Line copied = budget.CopyToNextYear().Value.Lines.Single();

        copied.Payers.ShouldBe([new Payer(Anna, 100)]);
        copied.PayerChanges.ShouldBeEmpty();
    }

    private static (BudgetAggregate Budget, Line Line) BudgetWithLine()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        Line line = budget.AddLine(
            new NewLine(home.Id, "Water", LineDirection.Expense, LineType.Fixed, [new Payer(Wilma, 100)], Beneficiary.Household),
            Members,
            new HashSet<BeneficiaryTagId>()).Value;
        budget.ClearDomainEvents();
        return (budget, line);
    }
}
