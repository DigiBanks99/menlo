using CSharpFunctionalExtensions;
using Menlo.Lib.Auth.ValueObjects;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget.Entities;

/// <summary>
/// Year copy with a home loan: R1 000 000 owed at the end of December 2026, 240 months left, at 10.50%.
/// </summary>
public sealed class BudgetHomeLoanCopyTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly HashSet<UserId> Members = [Wilma];
    private static readonly DateOnly January = new(2027, 1, 1);
    private static readonly DateOnly NextJanuary = new(2028, 1, 1);
    private static readonly RentalUnitId Cottage = RentalUnitId.NewId();

    [Test]
    public void NextYearStartsWithWhatIsOwedAtTheEndOfDecember()
    {
        BudgetAggregate budget = NewBudget(out HomeLoan loan);
        HomeLoanMonth december = budget.HomeLoanMonths(January)[^1];

        BudgetAggregate next = budget.CopyToNextYear(currentMonth: January, interestRates: [Rate(January, 10.5m)]).Value;

        HomeLoan copy = next.HomeLoan.ShouldNotBeNull();
        IReadOnlyList<HomeLoanMonth> months = next.HomeLoanMonths(NextJanuary);
        copy.ShouldSatisfyAllConditions(
            l => l.Owed.ShouldBe(december.OwedAtEnd),
            l => l.OwedAtEndOf.ShouldBe(new DateOnly(2027, 12, 1)),
            l => l.MonthsLeft.ShouldBe(228),
            l => l.IsCarriedOver.ShouldBeTrue(),
            l => l.BudgetId.ShouldBe(next.Id));
        ItShouldUseNextYearsCopiesOfTheLines();
        months[0].Repayment.Amount.ShouldBe(december.Repayment.Amount, 1m);
        Planned(next, copy.InterestLineId).ShouldBe(months.Select(month => month.Interest.Amount));
        Planned(next, copy.CapitalLineId).ShouldBe(months.Select(month => month.Capital.Amount));
        next.Commit(1, [new LineAmount(copy.InterestLineId, Rand(1))], January).Error.ShouldBeOfType<LineIsWorkedOutByHomeLoanError>();

        void ItShouldUseNextYearsCopiesOfTheLines()
        {
            foreach (HomeLoanLineKind kind in Enum.GetValues<HomeLoanLineKind>())
            {
                CopiedFrom(next, copy.LineFor(kind)).ShouldBe(loan.LineFor(kind));
            }
        }
    }

    [Test]
    public void NextYearsRatesComeFromTheOnesGivenAlsoOneThatStartsLater()
    {
        BudgetAggregate next = NewBudget(out _).CopyToNextYear(
            currentMonth: January,
            interestRates: [Rate(January, 10.5m), Rate(new(2027, 9, 1), 10m), Rate(new(2028, 6, 15), 9.5m), Rate(new(2029, 1, 1), 9m)]).Value;

        next.HomeLoan!.Rates.Select(rate => (rate.CountsFrom, rate.Percent)).ShouldBe([(new(2027, 9, 1), 10m), (new(2028, 6, 15), 9.5m)]);
    }

    [Test]
    public void WithoutARateOnTheFirstOfJanuaryTheLoanKeepsItsLastOne()
    {
        BudgetAggregate next = NewBudget(out _).CopyToNextYear(currentMonth: January, interestRates: [Rate(new(2028, 6, 1), 9m)]).Value;

        next.HomeLoan!.Rates.Select(rate => (rate.CountsFrom, rate.Percent)).ShouldBe([(January, 10.5m), (new(2028, 6, 1), 9m)]);
    }

    [Test]
    public void TheLoansLinesCarryWhateverTheChecklistSaysAboutThem()
    {
        BudgetAggregate budget = NewBudget(out HomeLoan loan);

        BudgetAggregate next = budget.CopyToNextYear(currentMonth: January, dismissZeroLines: true).Value;

        budget.LinesPlannedAtZeroAllYear(January).ShouldBeEmpty();
        budget.EventLinesToChoose(January).ShouldBeEmpty();
        CopiedFrom(next, next.HomeLoan!.ExtraPaymentsLineId).ShouldBe(loan.ExtraPaymentsLineId);
        next.Lines.Count.ShouldBe(budget.Lines.Count);
    }

    [Test]
    public void ALoanThatIsPaidOffByDecemberIsNotCopiedAndItsLinesAreLikeAnyOthers()
    {
        BudgetAggregate budget = NewBudget(out HomeLoan loan, monthsLeft: 11);

        BudgetAggregate next = budget.CopyToNextYear(currentMonth: January).Value;
        BudgetAggregate without = budget.CopyToNextYear(currentMonth: January, dismissZeroLines: true).Value;

        budget.CarriesHomeLoan(January).ShouldBeFalse();
        next.HomeLoan.ShouldBeNull();
        Planned(next, next.Lines.Single(line => line.CopiedFromLineId == loan.InterestLineId).Id).ShouldAllBe(amount => amount == 0m);
        budget.LinesPlannedAtZeroAllYear(January).Select(line => line.Id).ShouldBe([loan.ExtraPaymentsLineId!.Value]);
        without.Lines.ShouldNotContain(line => line.CopiedFromLineId == loan.ExtraPaymentsLineId);
    }

    [Test]
    public void ALoanOwedAtTheEndOfDecemberStartsNextYearAsItWasTyped()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        DateOnly december = new(2027, 12, 1);
        budget.SetUpHomeLoan(Setup(240) with { OwedAtEndOf = december }, Members, december, new HashSet<RentalUnitId> { Cottage }).IsSuccess.ShouldBeTrue();

        HomeLoan copy = budget.CopyToNextYear(currentMonth: december).Value.HomeLoan.ShouldNotBeNull();

        copy.Owed.ShouldBe(Rand(1_000_000));
        copy.MonthsLeft.ShouldBe(240);
    }

    [Test]
    public void TheRentalShareCarriesAndALineThatFollowsTheInterestFollowsNextYears()
    {
        BudgetAggregate budget = NewBudget(out HomeLoan loan);
        Line follower = budget.AddLine(
            new NewLine(budget.Lines.First().CategoryId, "Tax back", LineDirection.Expense, LineType.Fixed, [new Payer(Wilma, 100)], Beneficiary.Household),
            Members,
            new HashSet<BeneficiaryTagId>()).Value;
        budget.SetPercentage(follower.Id, Percentage.Create(10m, PercentageBase.OfLine(loan.InterestLineId)).Value, January).IsSuccess.ShouldBeTrue();

        BudgetAggregate next = budget.CopyToNextYear(currentMonth: January).Value;

        foreach (LineId? shared in new[] { next.HomeLoan!.InterestLineId, next.HomeLoan.HomeownersInsuranceLineId })
        {
            next.Lines.Single(line => line.Id == shared).RentalShares.ShouldHaveSingleItem()
                .ShouldSatisfyAllConditions(share => share.Percent.ShouldBe(30m), share => share.FromMonth.ShouldBe(1));
        }

        Planned(next, next.Lines.Single(line => line.CopiedFromLineId == follower.Id).Id)
            .ShouldBe(Planned(next, next.HomeLoan.InterestLineId).Select(amount => decimal.Round(amount * 0.1m, 2, MidpointRounding.AwayFromZero)));
    }

    [Test]
    public void AChangeToThisYearsLoanStartsNextYearsAgain()
    {
        BudgetAggregate budget = NewBudget(out HomeLoan loan);
        BudgetAggregate next = budget.CopyToNextYear(currentMonth: January).Value;
        decimal owed = next.HomeLoan!.Owed.Amount;

        bool unchanged = budget.CarryHomeLoanTo(next, January);
        budget.Override(loan.CapitalLineId, 6, Rand(50_000), January).IsSuccess.ShouldBeTrue();
        bool changed = budget.CarryHomeLoanTo(next, January);

        unchanged.ShouldBeFalse();
        changed.ShouldBeTrue();
        next.HomeLoan.Owed.ShouldBe(budget.HomeLoanMonths(January)[^1].OwedAtEnd);
        next.HomeLoan.Owed.Amount.ShouldBeLessThan(owed - 40_000m);
        Planned(next, next.HomeLoan.InterestLineId).ShouldBe(next.HomeLoanMonths(NextJanuary).Select(month => month.Interest.Amount));
    }

    [Test]
    public void ALoanSetUpInNextYearsBudgetKeepsWhatWasTyped()
    {
        BudgetAggregate budget = NewBudget(out HomeLoan loan);
        BudgetAggregate next = budget.CopyToNextYear(currentMonth: January).Value;
        DateOnly december = new(2027, 12, 1);
        HomeLoan copy = next.HomeLoan!;
        next.RemoveHomeLoan(december).IsSuccess.ShouldBeTrue();
        next.SetUpHomeLoan(
            Setup(200) with
            {
                Owed = Rand(900_000),
                OwedAtEndOf = december,
                Interest = new ExistingHomeLoanLine(copy.InterestLineId),
                Capital = new ExistingHomeLoanLine(copy.CapitalLineId),
                ExtraPayments = null,
                HomeownersInsurance = null,
                RentalShare = null
            },
            Members,
            december).IsSuccess.ShouldBeTrue();

        budget.Override(loan.CapitalLineId, 12, Rand(50_000), december).IsSuccess.ShouldBeTrue();

        budget.CarryHomeLoanTo(next, december).ShouldBeFalse();
        next.HomeLoan!.Owed.ShouldBe(Rand(900_000));
    }

    [Test]
    public void OnlyTheYearAfterCanCarryTheLoan() =>
        Should.Throw<ArgumentException>(() => NewBudget(out _).CarryHomeLoanTo(BudgetAggregate.Create(2029).Value, January));

    private static BudgetAggregate NewBudget(out HomeLoan loan, int monthsLeft = 240)
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        loan = budget.SetUpHomeLoan(Setup(monthsLeft), Members, January, new HashSet<RentalUnitId> { Cottage }).Value;
        return budget;
    }

    private static HomeLoanSetup Setup(int monthsLeft) => new(
        Rand(1_000_000),
        new DateOnly(2026, 12, 1),
        monthsLeft,
        [Rate(January, 10.5m)],
        new NewHomeLoanLine(),
        new NewHomeLoanLine(),
        new NewHomeLoanLine(),
        new NewHomeLoanLine(Rand(1_000)),
        null,
        null,
        [new Payer(Wilma, 100)],
        RentalShare: new HomeLoanRentalShare(Cottage, 30m));

    private static LineId? CopiedFrom(BudgetAggregate next, LineId? lineId) =>
        lineId is null ? null : next.Lines.Single(line => line.Id == lineId).CopiedFromLineId;

    private static Dated<InterestRate> Rate(DateOnly countsFrom, decimal percent) => new(InterestRate.Create(percent).Value, countsFrom);

    private static IEnumerable<decimal> Planned(BudgetAggregate budget, LineId lineId) =>
        budget.Lines.Single(line => line.Id == lineId).PlannedAmounts.OrderBy(month => month.Month).Select(month => month.Amount.Amount);

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;
}
