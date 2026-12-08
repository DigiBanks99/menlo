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
/// Year copy: next year's budget, made from this one.
/// </summary>
public sealed class BudgetCopyTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly UserId Pieter = UserId.NewId();
    private static readonly DateOnly January2027 = new(2027, 1, 1);

    [Test]
    public void NextYearHasTheSameCategoriesUnderTheSameParents()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", null).Value;
        budget.AddCategory("Water", home.Id);
        budget.AddCategory("School", null);

        BudgetAggregate next = budget.CopyToNextYear().Value;

        ItShouldBeNextYear();
        ItShouldHaveTheSameTree();
        ItShouldGiveThemTheirOwnIds();

        void ItShouldBeNextYear() => next.ShouldSatisfyAllConditions(
            n => n.Year.ShouldBe(2028),
            n => n.Id.ShouldNotBe(budget.Id),
            n => n.Categories.ShouldAllBe(c => c.BudgetId == n.Id));

        void ItShouldHaveTheSameTree() => Tree(next).ShouldBe(Tree(budget), ignoreOrder: true);

        void ItShouldGiveThemTheirOwnIds() => next.Categories.Select(c => c.Id)
            .Intersect(budget.Categories.Select(c => c.Id)).ShouldBeEmpty();

        static IEnumerable<(string Name, string? Parent)> Tree(BudgetAggregate b) =>
            b.Categories.Select(c => (c.Name, b.Categories.SingleOrDefault(p => p.Id == c.ParentId)?.Name));
    }

    [Test]
    public void ACategoryThatIsSetUpStaysSetUp()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", null).Value;
        budget.AddCategory("School", null);
        Line water = AddLine(budget, home, "Water");
        budget.Commit(1, [Amount(water, 100)], January2027);

        BudgetAggregate next = budget.CopyToNextYear().Value;

        ItShouldCarryWhichAreSetUp();

        void ItShouldCarryWhichAreSetUp() => next.Categories.ToDictionary(c => c.Name, c => c.IsSetUp)
            .ShouldBe(new Dictionary<string, bool> { ["Home"] = true, ["School"] = false });
    }

    [Test]
    public void EachLineIsCopiedWithAnIdentityLinkToTheLineItCameFrom()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", null).Value;
        Line water = AddLine(budget, home, "Water");
        Line rates = AddLine(budget, home, "Rates");

        BudgetAggregate next = budget.CopyToNextYear().Value;

        ItShouldPointEachCopyAtItsLine();
        ItShouldGiveEachCopyItsOwnId();
        ItShouldPutEachInNextYearsCopyOfItsCategory();

        void ItShouldPointEachCopyAtItsLine() => next.Lines.Select(l => (l.Name, l.CopiedFromLineId))
            .ShouldBe([("Water", water.Id), ("Rates", rates.Id)]);

        void ItShouldGiveEachCopyItsOwnId() => next.Lines.ShouldAllBe(l => l.Id != water.Id && l.Id != rates.Id);

        void ItShouldPutEachInNextYearsCopyOfItsCategory() => next.Lines.ShouldAllBe(l =>
            l.BudgetId == next.Id && l.CategoryId == next.Categories.Single().Id);
    }

    [Test]
    public void ALineAddedToABudgetComesFromNoLine()
    {
        BudgetAggregate budget = NewBudget();
        Line water = AddLine(budget, budget.AddCategory("Home", null).Value, "Water");

        ItShouldHaveNoLineItCameFrom();

        void ItShouldHaveNoLineItCameFrom() => water.CopiedFromLineId.ShouldBeNull();
    }

    [Test]
    public void ALineKeepsWhatItIs()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", null).Value;
        BeneficiaryTagId granny = BeneficiaryTagId.NewId();
        RentalUnitId cottage = RentalUnitId.NewId();
        Line rent = budget.AddLine(
            new NewLine(
                home.Id,
                "Cottage rent",
                LineDirection.Income,
                LineType.Variable,
                [new Payer(Wilma, 60), new Payer(Pieter, 40)],
                Beneficiary.ForTag(granny),
                CanBeCut: true,
                RentalUnitId: cottage,
                TakesPayments: false),
            new HashSet<UserId> { Wilma, Pieter },
            new HashSet<BeneficiaryTagId> { granny },
            new HashSet<RentalUnitId> { cottage }).Value;

        Line copy = budget.CopyToNextYear().Value.Lines.Single();

        ItShouldBeTheSameLine();

        void ItShouldBeTheSameLine() => copy.ShouldSatisfyAllConditions(
            c => c.Name.ShouldBe(rent.Name),
            c => c.Direction.ShouldBe(LineDirection.Income),
            c => c.LineType.ShouldBe(LineType.Variable),
            c => c.Payers.ShouldBe(rent.Payers),
            c => c.Beneficiary.ShouldBe(Beneficiary.ForTag(granny)),
            c => c.CanBeCut.ShouldBeTrue(),
            c => c.RentalUnitId.ShouldBe(cottage),
            c => c.TakesPayments.ShouldBeFalse());
    }

    [Test]
    public void TheBaselineIsDecembersWithEveryDatedChangeAppliedFromJanuary()
    {
        BudgetAggregate budget = NewBudget();
        Line water = AddLine(budget, budget.AddCategory("Home", null).Value, "Water");
        budget.Commit(1, [Amount(water, 100)], January2027);
        budget.Commit(4, [Amount(water, 150)], January2027);
        budget.Commit(9, [Amount(water, 180)], January2027);

        Line copy = budget.CopyToNextYear().Value.Lines.Single();

        ItShouldHaveOneChangeFromJanuaryAtDecembersBaseline();

        void ItShouldHaveOneChangeFromJanuaryAtDecembersBaseline() => copy.Changes.ShouldHaveSingleItem()
            .ShouldSatisfyAllConditions(c => c.Month.ShouldBe(1), c => c.Amount.Amount.ShouldBe(180m));
    }

    [Test]
    public void YearlyChangesArePlannedAgainAtLastYearsRate()
    {
        BudgetAggregate budget = NewBudget();
        Line water = AddLine(budget, budget.AddCategory("Home", null).Value, "Water");
        Line rates = AddLine(budget, budget.AddCategory("Rates", null).Value, "Rates");
        budget.Commit(1, [Amount(water, 1000), Amount(rates, 500)], January2027);
        YearlyChange percentage = budget.AddYearlyChange(water.Id, 6, 10m, null, January2027).Value;
        YearlyChange fixedAmount = budget.AddYearlyChange(rates.Id, 3, null, Money.Create(50, "ZAR").Value, January2027).Value;

        BudgetAggregate next = budget.CopyToNextYear().Value;
        Line waterCopy = next.Lines.Single(l => l.CopiedFromLineId == water.Id);
        Line ratesCopy = next.Lines.Single(l => l.CopiedFromLineId == rates.Id);

        ItShouldPlanThePercentageAgainFromTheSameMonth();
        ItShouldPlanTheAmountAgainFromTheSameMonth();
        ItShouldGiveTheNewChangesTheirOwnIds();
        ItShouldStartNextYearAtThisYearsDecemberAmount();
        ItShouldRaiseNextYearAtTheSameRateOnTopOfIt();
        ItShouldLeaveThisYearsChangesAlone();

        void ItShouldPlanThePercentageAgainFromTheSameMonth() => waterCopy.YearlyChanges.ShouldHaveSingleItem()
            .ShouldSatisfyAllConditions(y => y.FromMonth.ShouldBe(6), y => y.Percent.ShouldBe(10m), y => y.Amount.ShouldBeNull());

        void ItShouldPlanTheAmountAgainFromTheSameMonth() => ratesCopy.YearlyChanges.ShouldHaveSingleItem()
            .ShouldSatisfyAllConditions(
                y => y.FromMonth.ShouldBe(3),
                y => y.Percent.ShouldBeNull(),
                y => y.Amount.ShouldBe(Money.Create(50, "ZAR").Value));

        void ItShouldGiveTheNewChangesTheirOwnIds() => waterCopy.YearlyChanges.Concat(ratesCopy.YearlyChanges)
            .Select(y => y.Id).Intersect([percentage.Id, fixedAmount.Id]).ShouldBeEmpty();

        void ItShouldStartNextYearAtThisYearsDecemberAmount() => waterCopy.Changes.ShouldHaveSingleItem()
            .ShouldSatisfyAllConditions(c => c.Month.ShouldBe(1), c => c.Amount.Amount.ShouldBe(1100m));

        void ItShouldRaiseNextYearAtTheSameRateOnTopOfIt() => Planned(waterCopy)
            .ShouldBe([1100m, 1100m, 1100m, 1100m, 1100m, 1210m, 1210m, 1210m, 1210m, 1210m, 1210m, 1210m]);

        void ItShouldLeaveThisYearsChangesAlone() => water.YearlyChanges.ShouldHaveSingleItem().Id.ShouldBe(percentage.Id);
    }

    [Test]
    public void ALineWithoutYearlyChangesCopiesWithoutAny()
    {
        BudgetAggregate budget = NewBudget();
        Line water = AddLine(budget, budget.AddCategory("Home", null).Value, "Water");
        budget.Commit(1, [Amount(water, 100)], January2027);

        Line copy = budget.CopyToNextYear().Value.Lines.Single();

        copy.YearlyChanges.ShouldBeEmpty();
    }

    [Test]
    public void ACopiedYearlyChangeCanBeRemovedFromNextYearWithoutTouchingThisYear()
    {
        BudgetAggregate budget = NewBudget();
        Line water = AddLine(budget, budget.AddCategory("Home", null).Value, "Water");
        budget.Commit(1, [Amount(water, 1000)], January2027);
        budget.AddYearlyChange(water.Id, 6, 10m, null, January2027);
        BudgetAggregate next = budget.CopyToNextYear().Value;
        Line copy = next.Lines.Single();

        next.RemoveYearlyChange(copy.Id, copy.YearlyChanges.Single().Id, new DateOnly(2028, 1, 1));

        Planned(copy).ShouldAllBe(amount => amount == 1100m);
        water.YearlyChanges.ShouldHaveSingleItem();
    }

    [Test]
    public void SeasonalVariationsAreCarriedInTheSameMonthsAtTheSameRate()
    {
        BudgetAggregate budget = NewBudget();
        Line power = AddLine(budget, budget.AddCategory("Home", null).Value, "Electricity");
        budget.Commit(1, [Amount(power, 1000)], January2027);
        SeasonalVariation winter = budget.AddSeasonalVariation(power.Id, [6, 7, 8], 25m, null, January2027).Value;
        SeasonalVariation december = budget.AddSeasonalVariation(power.Id, [12], null, Money.Create(300, "ZAR").Value, January2027).Value;

        BudgetAggregate next = budget.CopyToNextYear().Value;
        Line copy = next.Lines.Single();

        ItShouldCarryBoth();
        ItShouldGiveTheCopiesTheirOwnIds();
        ItShouldStartNextYearAtTheBaselineWithoutTheSeasonalRise();
        ItShouldShapeTheSameMonthsAgain();
        ItShouldLeaveThisYearsVariationsAlone();

        void ItShouldCarryBoth() => copy.SeasonalVariations.OrderBy(v => v.Months[0]).ShouldSatisfyAllConditions(
            v => v.Count().ShouldBe(2),
            v => v.First().Months.ShouldBe([6, 7, 8]),
            v => v.First().Percent.ShouldBe(25m),
            v => v.First().Amount.ShouldBeNull(),
            v => v.Last().Months.ShouldBe([12]),
            v => v.Last().Percent.ShouldBeNull(),
            v => v.Last().Amount.ShouldBe(Money.Create(300, "ZAR").Value));

        void ItShouldGiveTheCopiesTheirOwnIds() => copy.SeasonalVariations.Select(v => v.Id)
            .Intersect([winter.Id, december.Id]).ShouldBeEmpty();

        // December is a seasonal month, but its R300 isn't part of the baseline: it comes round again in December
        void ItShouldStartNextYearAtTheBaselineWithoutTheSeasonalRise() => copy.Changes.ShouldHaveSingleItem()
            .ShouldSatisfyAllConditions(c => c.Month.ShouldBe(1), c => c.Amount.Amount.ShouldBe(1000m));

        void ItShouldShapeTheSameMonthsAgain() => Planned(copy)
            .ShouldBe([1000m, 1000m, 1000m, 1000m, 1000m, 1250m, 1250m, 1250m, 1000m, 1000m, 1000m, 1300m]);

        void ItShouldLeaveThisYearsVariationsAlone() => power.SeasonalVariations.Select(v => v.Id)
            .ShouldBe([winter.Id, december.Id], ignoreOrder: true);
    }

    [Test]
    public void ACopiedVariationShapesEveryChosenMonthEvenOnesThatWereFrozenWhenItWasAdded()
    {
        BudgetAggregate budget = NewBudget();
        Line power = AddLine(budget, budget.AddCategory("Home", null).Value, "Electricity");
        budget.Commit(1, [Amount(power, 1000)], January2027);
        budget.AddSeasonalVariation(power.Id, [3, 7], 10m, null, new DateOnly(2027, 7, 1));

        Line copy = budget.CopyToNextYear().Value.Lines.Single();

        Planned(copy)[2].ShouldBe(1100m);
        Planned(copy)[6].ShouldBe(1100m);
        copy.SeasonalVariations.Single().AppliesIn(3).ShouldBeTrue();
    }

    [Test]
    public void ALineWithoutSeasonalVariationsCopiesWithoutAny()
    {
        BudgetAggregate budget = NewBudget();
        Line water = AddLine(budget, budget.AddCategory("Home", null).Value, "Water");
        budget.Commit(1, [Amount(water, 100)], January2027);

        Line copy = budget.CopyToNextYear().Value.Lines.Single();

        copy.SeasonalVariations.ShouldBeEmpty();
    }

    [Test]
    public void ACopiedSeasonalVariationCanBeRemovedFromNextYearWithoutTouchingThisYear()
    {
        BudgetAggregate budget = NewBudget();
        Line power = AddLine(budget, budget.AddCategory("Home", null).Value, "Electricity");
        budget.Commit(1, [Amount(power, 1000)], January2027);
        budget.AddSeasonalVariation(power.Id, [6], 10m, null, January2027);
        BudgetAggregate next = budget.CopyToNextYear().Value;
        Line copy = next.Lines.Single();

        next.RemoveSeasonalVariation(copy.Id, copy.SeasonalVariations.Single().Id, new DateOnly(2028, 1, 1));

        Planned(copy).ShouldAllBe(amount => amount == 1000m);
        power.SeasonalVariations.ShouldHaveSingleItem();
        Planned(power)[5].ShouldBe(1100m);
    }

    [Test]
    public void AllTwelveMonthsArePlannedAtTheBaseline()
    {
        BudgetAggregate budget = NewBudget();
        Line water = AddLine(budget, budget.AddCategory("Home", null).Value, "Water");
        budget.Commit(1, [Amount(water, 100)], January2027);
        budget.Commit(7, [Amount(water, 120)], January2027);

        Line copy = budget.CopyToNextYear().Value.Lines.Single();

        ItShouldPlanEveryMonth();

        void ItShouldPlanEveryMonth() => copy.PlannedAmounts.OrderBy(p => p.Month).Select(p => (p.Month, p.Amount.Amount))
            .ShouldBe(Enumerable.Range(1, 12).Select(m => (m, 120m)));
    }

    [Test]
    public void OverridesStayBehind()
    {
        BudgetAggregate budget = NewBudget();
        Line water = AddLine(budget, budget.AddCategory("Home", null).Value, "Water");
        budget.Commit(1, [Amount(water, 100)], January2027);
        budget.Override(water.Id, 12, Money.Create(900m, "ZAR").Value, January2027);

        Line copy = budget.CopyToNextYear().Value.Lines.Single();

        ItShouldHaveNoOverrides();
        ItShouldPlanEveryMonthAtTheBaselineWithNothingBeneath();

        void ItShouldHaveNoOverrides() => copy.Overrides.ShouldBeEmpty();

        void ItShouldPlanEveryMonthAtTheBaselineWithNothingBeneath() => copy.PlannedAmounts
            .ShouldAllBe(p => p.Amount.Amount == 100m && p.CalculatedAmount.Amount == 100m);
    }

    [Test]
    public void ALineEndedBeforeDecemberIsPlannedAtRandZero()
    {
        BudgetAggregate budget = NewBudget();
        Line water = AddLine(budget, budget.AddCategory("Home", null).Value, "Water");
        budget.Commit(1, [Amount(water, 100)], January2027);
        budget.Commit(6, [Amount(water, 0)], January2027);

        Line copy = budget.CopyToNextYear().Value.Lines.Single();

        ItShouldPlanNothing();

        void ItShouldPlanNothing() => copy.PlannedAmounts.ShouldAllBe(p => p.Amount.Amount == 0m);
    }

    [Test]
    public void APayslipCarriesWithItsNetPayAndItsLines()
    {
        BudgetAggregate budget = NewBudget();
        Payslip payslip = budget.AddPayslip("Main job", Wilma, new HashSet<UserId> { Wilma }).Value;
        Category tax = budget.AddCategory("Tax", null).Value;
        Line paye = budget.AddLine(
            new NewLine(tax.Id, "PAYE", LineDirection.Expense, LineType.Fixed, [], Beneficiary.ForMember(Wilma),
                PayslipId: payslip.Id, PayslipKind: PayslipKind.Tax),
            new HashSet<UserId> { Wilma },
            new HashSet<BeneficiaryTagId>()).Value;

        BudgetAggregate next = budget.CopyToNextYear().Value;
        Payslip copied = next.Payslips.ShouldHaveSingleItem();

        ItShouldBeTheSamePayslip();
        ItShouldPointAtNextYearsNetPay();
        ItShouldKeepItsLinesOnIt();

        void ItShouldBeTheSamePayslip() => copied.ShouldSatisfyAllConditions(
            p => p.Id.ShouldNotBe(payslip.Id),
            p => p.BudgetId.ShouldBe(next.Id),
            p => p.Name.ShouldBe("Main job"),
            p => p.OwnerId.ShouldBe(Wilma));

        void ItShouldPointAtNextYearsNetPay() => next.Lines.Single(l => l.Id == copied.NetPayLineId)
            .CopiedFromLineId.ShouldBe(payslip.NetPayLineId);

        void ItShouldKeepItsLinesOnIt() => next.Lines.Single(l => l.CopiedFromLineId == paye.Id)
            .ShouldSatisfyAllConditions(
                l => l.PayslipId.ShouldBe(copied.Id),
                l => l.PayslipKind.ShouldBe(PayslipKind.Tax),
                l => l.TakesPayments.ShouldBeFalse());
    }

    [Test]
    public void ThisYearDoesNotChange()
    {
        BudgetAggregate budget = NewBudget();
        Line water = AddLine(budget, budget.AddCategory("Home", null).Value, "Water");
        budget.Commit(3, [Amount(water, 100)], January2027);
        budget.ClearDomainEvents();

        budget.CopyToNextYear();

        ItShouldStayAsItWas();

        void ItShouldStayAsItWas() => budget.ShouldSatisfyAllConditions(
            b => b.Year.ShouldBe(2027),
            b => b.Lines.ShouldHaveSingleItem().ShouldBe(water),
            b => water.Changes.ShouldHaveSingleItem().Month.ShouldBe(3),
            b => b.DomainEvents.ShouldBeEmpty());
    }

    [Test]
    public void AKeptEventLineCarriesItsAmountsInTheSameMonths()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", null).Value;
        Line service = AddLine(budget, home, "Car service", LineType.Event);
        budget.SetEventAmount(service.Id, 9, Money.Create(2400, "ZAR").Value, January2027);

        BudgetAggregate next = budget.CopyToNextYear([], null, [new EventLineChoice(service.Id, true)]).Value;
        Line copy = next.Lines.Single();

        ItShouldKeepTheEventLine();
        ItShouldKeepTheAmountInItsMonth();
        ItShouldPlanR0InEveryOtherMonth();

        void ItShouldKeepTheEventLine() => copy.ShouldSatisfyAllConditions(
            l => l.LineType.ShouldBe(LineType.Event),
            l => l.CopiedFromLineId.ShouldBe(service.Id));

        void ItShouldKeepTheAmountInItsMonth() => copy.EventAmounts.ShouldHaveSingleItem()
            .ShouldSatisfyAllConditions(e => e.Month.ShouldBe(9), e => e.Amount.Amount.ShouldBe(2400m));

        void ItShouldPlanR0InEveryOtherMonth() => Planned(copy)
            .ShouldBe([0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 2400m, 0m, 0m, 0m]);
    }

    [Test]
    public void AnEventLineTheChecklistLeavesOutIsKept()
    {
        BudgetAggregate budget = NewBudget();
        Line service = AddLine(budget, budget.AddCategory("Home", null).Value, "Car service", LineType.Event);

        BudgetAggregate next = budget.CopyToNextYear().Value;

        next.Lines.ShouldHaveSingleItem().CopiedFromLineId.ShouldBe(service.Id);
    }

    [Test]
    public void ADismissedEventLineIsLeftBehindWithoutTheLinesAround()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", null).Value;
        Line service = AddLine(budget, home, "Car service", LineType.Event);
        Line water = AddLine(budget, home, "Water");
        budget.Commit(1, [Amount(water, 100)], January2027);

        BudgetAggregate next = budget.CopyToNextYear([], null, [new EventLineChoice(service.Id, false)]).Value;

        next.Lines.ShouldHaveSingleItem().CopiedFromLineId.ShouldBe(water.Id);
    }

    [Test]
    public void ALinePlannedAtR0AllYearIsLeftOutWhenChosen()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", null).Value;
        Line ended = AddLine(budget, home, "Old levy");
        Line water = AddLine(budget, home, "Water");
        budget.Commit(1, [Amount(ended, 0), Amount(water, 100)], January2027);

        BudgetAggregate dismissed = budget.CopyToNextYear(dismissZeroLines: true).Value;
        BudgetAggregate carried = budget.CopyToNextYear(dismissZeroLines: false).Value;

        ItShouldDismissItWhenChosen();
        ItShouldCarryItWhenNot();

        void ItShouldDismissItWhenChosen() => dismissed.Lines.ShouldHaveSingleItem().CopiedFromLineId.ShouldBe(water.Id);

        void ItShouldCarryItWhenNot() => carried.Lines.Count.ShouldBe(2);
    }

    [Test]
    public void ALineThatIsPlannedInAnyMonthIsNotDismissed()
    {
        BudgetAggregate budget = NewBudget();
        Line water = AddLine(budget, budget.AddCategory("Home", null).Value, "Water");
        budget.Commit(1, [Amount(water, 0)], January2027);
        budget.Commit(11, [Amount(water, 50)], January2027);

        BudgetAggregate next = budget.CopyToNextYear(dismissZeroLines: true).Value;

        next.Lines.ShouldHaveSingleItem().CopiedFromLineId.ShouldBe(water.Id);
    }

    [Test]
    public void AProposalThatOnlyTouchedDismissedLinesIsDismissed()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", null).Value;
        Line ended = AddLine(budget, home, "Old levy");
        Line water = AddLine(budget, home, "Water");
        budget.Commit(1, [Amount(ended, 0), Amount(water, 100)], January2027);
        Proposal onlyEnded = budget.CreateProposal("Levy back").Value;
        budget.StageDatedChange(onlyEnded.Id, ended.Id, 6, Money.Create(80, "ZAR").Value);
        Proposal both = budget.CreateProposal("Both").Value;
        budget.StageDatedChange(both.Id, ended.Id, 6, Money.Create(80, "ZAR").Value);
        budget.StageDatedChange(both.Id, water.Id, 6, Money.Create(120, "ZAR").Value);

        BudgetAggregate next = budget.CopyToNextYear(dismissZeroLines: true).Value;

        next.Proposals.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            p => p.Name.ShouldBe("Both"),
            p => p.Changes.ShouldHaveSingleItem());
    }

    [Test]
    public void AChoiceForALineTheBudgetDoesNotHaveOrThatIsNotAnEventLineIsRefused()
    {
        BudgetAggregate budget = NewBudget();
        Line water = AddLine(budget, budget.AddCategory("Home", null).Value, "Water");
        LineId missing = LineId.NewId();

        Result<BudgetAggregate, BudgetError> unknown = budget.CopyToNextYear([], null, [new EventLineChoice(missing, false)]);
        Result<BudgetAggregate, BudgetError> notEvent = budget.CopyToNextYear([], null, [new EventLineChoice(water.Id, false)]);

        ItShouldRefuseTheUnknownLine();
        ItShouldRefuseTheLineThatIsNotAnEventLine();

        void ItShouldRefuseTheUnknownLine() => unknown.Error.ShouldBeOfType<LineNotFoundError>().LineId.ShouldBe(missing);

        void ItShouldRefuseTheLineThatIsNotAnEventLine() => notEvent.Error.ShouldBeOfType<NotAnEventLineError>().LineId.ShouldBe(water.Id);
    }

    [Test]
    public void TheCopyIsAnnounced()
    {
        BudgetAggregate budget = NewBudget();

        BudgetAggregate next = budget.CopyToNextYear().Value;

        ItShouldAnnounceTheNewBudgetAndWhereItCameFrom();

        void ItShouldAnnounceTheNewBudgetAndWhereItCameFrom() => next.DomainEvents.OfType<BudgetCopiedEvent>()
            .ShouldHaveSingleItem().ShouldBe(new BudgetCopiedEvent(next.Id, 2028, budget.Id));
    }

    [Test]
    public void TheLastBudgetYearCanNotBeCopied()
    {
        BudgetAggregate budget = BudgetAggregate.Create(BudgetAggregate.MaxYear).Value;

        Result<BudgetAggregate, BudgetError> result = budget.CopyToNextYear();

        ItShouldBeRefused();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<InvalidBudgetYearError>().Year.ShouldBe(BudgetAggregate.MaxYear + 1);
    }

    private static decimal[] Planned(Line line) =>
        [.. line.PlannedAmounts.OrderBy(p => p.Month).Select(p => p.Amount.Amount)];

    private static LineAmount Amount(Line line, decimal amount) =>
        new(line.Id, Money.Create(amount, "ZAR").Value);

    private static Line AddLine(BudgetAggregate budget, Category category, string name, LineType lineType = LineType.Fixed) => budget.AddLine(
        new NewLine(
            category.Id,
            name,
            LineDirection.Expense,
            lineType,
            [new Payer(Wilma, 100)],
            Beneficiary.Household),
        new HashSet<UserId> { Wilma },
        new HashSet<BeneficiaryTagId>()).Value;

    private static BudgetAggregate NewBudget() => BudgetAggregate.Create(2027).Value;
}
