using CSharpFunctionalExtensions;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.GlobalVariables.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget.Entities;

/// <summary>
/// The home loan in the 2027 budget, with the current month pinned to May: R1 000 000 owed at the end of April at 10.50%,
/// with 240 months left, unless a test says otherwise.
/// </summary>
public sealed class BudgetHomeLoanTests
{
    private const decimal Repayment = 9_983.80m;
    private const decimal MayInterest = 8_917.81m;

    private static readonly UserId Wilma = UserId.NewId();
    private static readonly HashSet<UserId> Members = [Wilma];
    private static readonly DateOnly April = new(2027, 4, 1);
    private static readonly DateOnly May = new(2027, 5, 1);

    [Test]
    public void SettingUpWithNewLinesMakesTheCategoryAndPlansEveryOpenMonth()
    {
        BudgetAggregate budget = NewBudget();

        HomeLoan loan = budget.SetUpHomeLoan(
            Setup() with
            {
                ExtraPayments = new NewHomeLoanLine(Rand(500)),
                HomeownersInsurance = new NewHomeLoanLine(Rand(300)),
                BondInsurance = new NewHomeLoanLine(),
                MonthlyFee = new NewHomeLoanLine(Rand(69))
            },
            Members,
            May).Value;

        Category top = budget.Categories.Single(c => c.IsTopLevel);
        top.Name.ShouldBe("Home loan");
        LinesUnder(budget, "Repayment").ShouldBe(["Interest", "Capital", "Extra payments"]);
        LinesUnder(budget, "Costs").ShouldBe(["Homeowner's insurance", "Bond insurance", "Bank's monthly fee"]);
        budget.Lines.ShouldAllBe(l => l.Direction == LineDirection.Expense && l.TakesPayments && l.Beneficiary == Beneficiary.Household);
        budget.Lines.Where(l => l.CanBeCut).ShouldHaveSingleItem().Id.ShouldBe(loan.ExtraPaymentsLineId!.Value);
        budget.Lines.Where(l => l.LineType == LineType.Variable).ShouldHaveSingleItem().Id.ShouldBe(loan.ExtraPaymentsLineId!.Value);
        Planned(budget, loan.InterestLineId, 5).ShouldBe(MayInterest);
        Enumerable.Range(5, 8).ShouldAllBe(m => Planned(budget, loan.InterestLineId, m) + Planned(budget, loan.CapitalLineId, m) == Repayment);
        Enumerable.Range(1, 4).ShouldAllBe(m => Planned(budget, loan.InterestLineId, m) == 0m);
        Planned(budget, loan.MonthlyFeeLineId!.Value, 12).ShouldBe(69m);
        budget.DomainEvents.OfType<HomeLoanSetUpEvent>().ShouldHaveSingleItem().HomeLoanId.ShouldBe(loan.Id);
    }

    [Test]
    public void ALineTheBudgetHasKeepsItsCategoryPayersAndHistoryAndLosesItsTypedChanges()
    {
        BudgetAggregate budget = NewBudget();
        Line bond = AddLine(budget, "Bond");
        budget.Commit(1, [new LineAmount(bond.Id, Rand(9_000))], new DateOnly(2027, 1, 1));
        budget.Commit(8, [new LineAmount(bond.Id, Rand(9_500))], May);
        budget.AddYearlyChange(bond.Id, 9, 5m, null, May);
        budget.AddSeasonalVariation(bond.Id, [12], 10m, null, May);
        budget.Override(bond.Id, 6, Rand(1), May);
        CategoryId category = bond.CategoryId;

        HomeLoan loan = budget.SetUpHomeLoan(Setup() with { Interest = new ExistingHomeLoanLine(bond.Id) }, Members, May).Value;

        loan.InterestLineId.ShouldBe(bond.Id);
        bond.CategoryId.ShouldBe(category);
        bond.Payers.ShouldHaveSingleItem().UserId.ShouldBe(Wilma);
        Planned(budget, bond.Id, 4).ShouldBe(9_000m);
        Planned(budget, bond.Id, 5).ShouldBe(MayInterest);
        bond.Changes.ShouldHaveSingleItem().Month.ShouldBe(1);
        bond.Overrides.ShouldBeEmpty();
        bond.YearlyChanges.ShouldBeEmpty();
        bond.SeasonalVariations.ShouldBeEmpty();
        LinesUnder(budget, "Repayment").ShouldBe(["Capital"]);
    }

    [Test]
    public void WhatIsOwedAtTheEndOfTheCurrentMonthLeavesThatMonthAsItWasPlanned()
    {
        BudgetAggregate budget = NewBudget();
        Line bond = AddLine(budget, "Bond");
        budget.Commit(5, [new LineAmount(bond.Id, Rand(9_000))], May);

        HomeLoan loan = budget.SetUpHomeLoan(Setup() with { OwedAtEndOf = new DateOnly(2027, 5, 31), Interest = new ExistingHomeLoanLine(bond.Id) }, Members, May).Value;

        loan.OwedAtEndOf.ShouldBe(May);
        Planned(budget, bond.Id, 5).ShouldBe(9_000m);
        Planned(budget, loan.CapitalLineId, 5).ShouldBe(0m);
        Planned(budget, bond.Id, 6).ShouldBe(8_630.14m);
        budget.HomeLoanMonths(May)[0].Month.ShouldBe(new DateOnly(2027, 6, 1));
    }

    [Test]
    public void MonthsThatWereOverAndNeverPlannedAreWorkedOutAndNotWritten()
    {
        BudgetAggregate budget = NewBudget();

        HomeLoan loan = budget.SetUpHomeLoan(Setup() with { OwedAtEndOf = new DateOnly(2026, 12, 1) }, Members, May).Value;

        IReadOnlyList<HomeLoanMonth> months = budget.HomeLoanMonths(May);
        months.Count.ShouldBe(12);
        months.ShouldAllBe(m => m.Repayment.Amount == Repayment);
        budget.Lines.Single(l => l.Id == loan.InterestLineId).PlannedAmounts.Select(p => p.Month).Order().ShouldBe(Enumerable.Range(5, 8));
        Planned(budget, loan.InterestLineId, 5).ShouldBe(months[4].Interest.Amount);
    }

    [Test]
    public void AFrozenMonthIsNeverWrittenAndCountsAsItWasPlanned()
    {
        BudgetAggregate budget = NewBudget();
        HomeLoan loan = budget.SetUpHomeLoan(Setup(), Members, May).Value;
        budget.Override(loan.CapitalLineId, 5, Rand(50_000), May);
        decimal june = Planned(budget, loan.InterestLineId, 6);

        budget.Override(loan.InterestLineId, 9, Rand(1), new DateOnly(2027, 8, 1));

        Planned(budget, loan.CapitalLineId, 5).ShouldBe(50_000m);
        Planned(budget, loan.InterestLineId, 6).ShouldBe(june);
        budget.HomeLoanMonths(new DateOnly(2027, 8, 1))[0].OwedAtEnd.Amount.ShouldBe(950_000m);
    }

    [Test]
    public void AMonthTypedOverCountsInWhatIsOwedAndPlansTheOtherLineAgain()
    {
        BudgetAggregate budget = NewBudget();
        HomeLoan loan = budget.SetUpHomeLoan(Setup(), Members, May).Value;

        PlannedAmount written = budget.Override(loan.CapitalLineId, 5, Rand(20_000), May).Value;

        written.Amount.Amount.ShouldBe(20_000m);
        written.CalculatedAmount.Amount.ShouldBe(Repayment - MayInterest);
        Planned(budget, loan.InterestLineId, 6).ShouldBe(8_457.53m);
        decimal lower = Planned(budget, loan.InterestLineId, 6) + Planned(budget, loan.CapitalLineId, 6);
        lower.ShouldBeLessThan(Repayment);

        budget.RemoveOverride(loan.CapitalLineId, 5, May).IsSuccess.ShouldBeTrue();

        (Planned(budget, loan.InterestLineId, 6) + Planned(budget, loan.CapitalLineId, 6)).ShouldBe(Repayment);
    }

    [Test]
    public void ALineThatFollowsTheInterestIsPlannedAfterIt()
    {
        BudgetAggregate budget = NewBudget();
        Line follower = AddLine(budget, "Follower");
        HomeLoan loan = budget.SetUpHomeLoan(Setup(), Members, May).Value;
        budget.SetPercentage(follower.Id, Percentage.Create(10m, PercentageBase.OfLine(loan.InterestLineId)).Value, May).IsSuccess.ShouldBeTrue();
        Planned(budget, follower.Id, 5).ShouldBe(891.78m);

        budget.Override(loan.CapitalLineId, 5, Rand(20_000), May);

        Planned(budget, follower.Id, 6).ShouldBe(845.75m);
    }

    [Test]
    public void AProposalsPreviewWorksTheLoanOutAgainWithTheLinesThatFollowItAndStoresNothing()
    {
        BudgetAggregate budget = NewBudget();
        Line follower = AddLine(budget, "Follower");
        HomeLoan loan = budget.SetUpHomeLoan(Setup(), Members, May).Value;
        budget.SetPercentage(follower.Id, Percentage.Create(10m, PercentageBase.OfLine(loan.InterestLineId)).Value, May);
        decimal stored = Planned(budget, loan.InterestLineId, 6);
        Proposal proposal = budget.CreateProposal("Pay more").Value;
        budget.StageOverride(proposal.Id, loan.CapitalLineId, 5, Rand(20_000), May).IsSuccess.ShouldBeTrue();

        PlanPreview preview = budget.Preview([proposal.Id], May).Value;

        Previewed(preview, loan.CapitalLineId, 5).ShouldBe(20_000m);
        Previewed(preview, loan.InterestLineId, 5).ShouldBe(MayInterest);
        Previewed(preview, loan.InterestLineId, 6).ShouldBe(8_457.53m);
        Previewed(preview, follower.Id, 6).ShouldBe(845.75m);
        Planned(budget, loan.InterestLineId, 6).ShouldBe(stored);

        budget.CommitProposal(proposal.Id, May).IsSuccess.ShouldBeTrue();

        Planned(budget, loan.InterestLineId, 6).ShouldBe(8_457.53m);
        Planned(budget, follower.Id, 6).ShouldBe(845.75m);
    }

    [Test]
    public void ALoanIsPaidOffDuringTheYear()
    {
        BudgetAggregate budget = NewBudget();

        HomeLoan loan = budget.SetUpHomeLoan(Setup() with { Owed = Rand(10_000), MonthsLeft = 2 }, Members, May).Value;

        budget.HomeLoanMonths(May)[1].OwedAtEnd.Amount.ShouldBe(0m);
        Enumerable.Range(7, 6).ShouldAllBe(m => Planned(budget, loan.InterestLineId, m) == 0m && Planned(budget, loan.CapitalLineId, m) == 0m);
    }

    [Test]
    public void TheLoanUsesTheRateThatCountsOnItsFirstDayAndThoseLaterInTheYear()
    {
        BudgetAggregate budget = NewBudget();

        HomeLoan loan = budget.SetUpHomeLoan(
            Setup() with { Rates = [Rate(2028, 1, 1, 9m), Rate(2027, 6, 1, 10.25m), Rate(2027, 1, 1, 10.5m), Rate(2025, 1, 1, 11m)] },
            Members,
            May).Value;

        loan.Rates.Select(r => (r.CountsFrom, r.Percent)).ShouldBe([(new DateOnly(2027, 1, 1), 10.5m), (new DateOnly(2027, 6, 1), 10.25m)]);
        budget.HomeLoanMonths(May)[1].Repayment.Amount.ShouldBeLessThan(Repayment);
    }

    [Test]
    public void ASecondLoanIsRefused()
    {
        BudgetAggregate budget = NewBudget();
        budget.SetUpHomeLoan(Setup(), Members, May);

        budget.SetUpHomeLoan(Setup(), Members, May).Error.ShouldBeOfType<HomeLoanExistsError>().Year.ShouldBe(2027);
    }

    [Test]
    [Arguments(0)]
    [Arguments(-1)]
    public void WhatIsOwedHasToBeAboveZero(decimal owed) =>
        ShouldRefuse<InvalidHomeLoanOwedError>(Setup() with { Owed = Rand(owed) });

    [Test]
    [Arguments(0)]
    [Arguments(481)]
    public void TheMonthsLeftHaveALimit(int monthsLeft) =>
        ShouldRefuse<InvalidHomeLoanMonthsLeftError>(Setup() with { MonthsLeft = monthsLeft }).MonthsLeft.ShouldBe(monthsLeft);

    [Test]
    [Arguments(2026, 11)]
    [Arguments(2027, 6)]
    public void WhatIsOwedIsAtTheEndOfAMonthFromLastDecemberToTheCurrentOne(int year, int month) =>
        ShouldRefuse<InvalidHomeLoanMonthError>(Setup() with { OwedAtEndOf = new DateOnly(year, month, 1) })
            .Message.ShouldBe("Give what you owe at the end of a month from December 2026 to May 2027.");

    [Test]
    [Arguments(2028, 1, "2027 is over, so its budget can't change.")]
    [Arguments(2026, 11, "The home loan can be set up in the 2027 budget from December 2026.")]
    [Arguments(2026, 12, "Give what you owe at the end of December 2026.")]
    public void TheMonthDependsOnWhereTheYearStands(int year, int month, string message) =>
        NewBudget().SetUpHomeLoan(Setup(), Members, new DateOnly(year, month, 1)).Error.Message.ShouldBe(message);

    [Test]
    public void ALoanWithoutARateOnItsFirstDayIsRefused()
    {
        ShouldRefuse<HomeLoanRateMissingError>(Setup() with { Rates = [] }).On.ShouldBe(May);
        ShouldRefuse<HomeLoanRateMissingError>(Setup() with { Rates = [Rate(2027, 5, 2, 10m)] });
    }

    [Test]
    public void ALineThatDoesNotFitIsRefusedWithTheReason()
    {
        BudgetAggregate budget = NewBudget();
        Payslip payslip = budget.AddPayslip("Main job", Wilma, Members).Value;
        Line bond = AddLine(budget, "Bond");
        Line follower = AddLine(budget, "Follower");
        budget.SetPercentage(follower.Id, Percentage.Create(10m, PercentageBase.OfLine(bond.Id)).Value, May);

        void ShouldNotFit(LineId lineId, string message)
        {
            HomeLoanLineNotUsableError error = budget.SetUpHomeLoan(Setup() with { Capital = new ExistingHomeLoanLine(lineId) }, Members, May)
                .Error.ShouldBeOfType<HomeLoanLineNotUsableError>();
            error.Message.ShouldBe(message);
            error.Kind.ShouldBe(HomeLoanLineKind.Capital);
            error.LineId.ShouldBe(lineId);
        }

        ShouldNotFit(AddLine(budget, "Gift", LineDirection.Income).Id, "Gift is income. The home loan uses expense lines.");
        ShouldNotFit(payslip.NetPayLineId, "Main job net pay is income. The home loan uses expense lines.");
        ShouldNotFit(AddLine(budget, "Tax", payslip: payslip.Id).Id, "Tax is part of a payslip, so the home loan can't use it.");
        ShouldNotFit(AddLine(budget, "Trip", type: LineType.Event).Id, "Trip is an event line, so the home loan can't use it.");
        ShouldNotFit(AddLine(budget, "Plan only", takesPayments: false).Id, "Plan only takes no payments, so the home loan can't use it.");
        ShouldNotFit(follower.Id, "Follower follows another line. Clear its percentage first.");
        budget.SetUpHomeLoan(Setup() with { Capital = new ExistingHomeLoanLine(bond.Id), MonthlyFee = new ExistingHomeLoanLine(bond.Id) }, Members, May)
            .Error.Message.ShouldBe("Bond is chosen twice. Choose another line.");
        budget.SetUpHomeLoan(Setup() with { Capital = new ExistingHomeLoanLine(LineId.NewId()) }, Members, May).Error.ShouldBeOfType<LineNotFoundError>();
        budget.HomeLoan.ShouldBeNull();
        budget.Categories.ShouldNotContain(c => c.Name == "Home loan");
    }

    [Test]
    public void NewLinesNeedPayersAndAmountsThatAreAllowed()
    {
        ShouldRefuse<InvalidPayersError>(Setup() with { Payers = [] });
        ShouldRefuse<PayerNotAMemberError>(Setup() with { Payers = [new Payer(UserId.NewId(), 100)] });
        ShouldRefuse<InvalidCommitError>(Setup() with { MonthlyFee = new NewHomeLoanLine(Rand(-1)) });
        ShouldRefuse<InvalidCategoryNameError>(Setup() with { CategoryName = " " });
    }

    [Test]
    public void ACategoryOfThatNameIsUsedOnlyWhileItHasNoLines()
    {
        BudgetAggregate empty = NewBudget();
        Category own = empty.AddCategory("home loan", null).Value;
        empty.SetUpHomeLoan(Setup(), Members, May).IsSuccess.ShouldBeTrue();
        empty.Categories.Single(c => c.Name == "Repayment").ParentId.ShouldBe(own.Id);

        BudgetAggregate taken = NewBudget();
        Category top = taken.AddCategory("Home loan", null).Value;
        AddLine(taken, "Bond", category: taken.AddCategory("Bank", top.Id).Value);
        taken.SetUpHomeLoan(Setup(), Members, May).Error.ShouldBeOfType<CategoryNameTakenError>();
        taken.Categories.Count.ShouldBe(2);
        taken.SetUpHomeLoan(Setup() with { CategoryName = "Bond" }, Members, May).IsSuccess.ShouldBeTrue();
        taken.Categories.ShouldContain(c => c.IsTopLevel && c.Name == "Bond");
    }

    [Test]
    public void EveryTypedChangeOnAWorkedOutLineIsRefused()
    {
        BudgetAggregate budget = NewBudget();
        Line other = AddLine(budget, "Other");
        HomeLoan loan = budget.SetUpHomeLoan(Setup(), Members, May).Value;
        Trigger trigger = budget.AddTrigger("Move", 8, May).Value;
        Percentage percentage = Percentage.Create(10m, PercentageBase.OfLine(other.Id)).Value;
        ProposalId proposal = budget.CreateProposal("Try").Value.Id;
        Payslip payslip = budget.AddPayslip("Main job", Wilma, Members).Value;

        foreach (LineId line in new[] { loan.InterestLineId, loan.CapitalLineId })
        {
            Result<Line, BudgetError> Edit(LineChanges changes) => budget.EditLine(line, changes, Members, new HashSet<BeneficiaryTagId>(), currentMonth: May);

            BudgetError[] refused =
            [
                budget.Commit(5, [new LineAmount(line, Rand(1))], May).Error,
                budget.AddYearlyChange(line, 6, 5m, null, May).Error,
                budget.AddSeasonalVariation(line, [6], 5m, null, May).Error,
                budget.AddConditionalChange(line, trigger.Id, 5m, null, May).Error,
                budget.SetPercentage(line, percentage, May).Error,
                budget.StageDatedChange(proposal, line, 6, Rand(1)).Error,
                budget.StageYearlyChange(proposal, line, 6, 5m, null, May).Error,
                budget.StageSeasonalVariation(proposal, line, [6], 5m, null, May).Error,
                budget.StageConditionalChange(proposal, line, trigger.Id, 5m, null).Error,
                budget.StagePercentage(proposal, line, percentage).Error,
                Edit(new LineChanges(LineType: LineType.Event)).Error,
                Edit(new LineChanges(PayslipId: payslip.Id, PayslipKind: PayslipKind.Tax)).Error
            ];

            refused.ShouldAllBe(e => e is LineIsWorkedOutByHomeLoanError);
            refused[0].Message.ShouldStartWith("The home loan works out this line's amount");
            Edit(new LineChanges(Name: "Renamed", LineType: LineType.Variable)).IsSuccess.ShouldBeTrue();
        }
    }

    [Test]
    public void AChangeStagedBeforeTheLoanTookTheLineOverPreviewsNothingAndCannotBeCommitted()
    {
        BudgetAggregate budget = NewBudget();
        Line bond = AddLine(budget, "Bond");
        Line other = AddLine(budget, "Other");
        ProposalId typed = budget.CreateProposal("Typed").Value.Id;
        budget.StageDatedChange(typed, bond.Id, 6, Rand(1));
        ProposalId follows = budget.CreateProposal("Follows").Value.Id;
        budget.StagePercentage(follows, bond.Id, Percentage.Create(10m, PercentageBase.OfLine(other.Id)).Value);
        budget.SetUpHomeLoan(Setup() with { Interest = new ExistingHomeLoanLine(bond.Id) }, Members, May);

        foreach (ProposalId proposal in new[] { typed, follows })
        {
            Previewed(budget.Preview([proposal], May).Value, bond.Id, 6).ShouldBe(Planned(budget, bond.Id, 6));
            budget.CommitProposal(proposal, May).Error.ShouldBeOfType<LineIsWorkedOutByHomeLoanError>().LineId.ShouldBe(bond.Id);
        }
    }

    [Test]
    public void ALineOfTheLoanCannotBeRemovedUntilTheLoanIs()
    {
        BudgetAggregate budget = NewBudget();
        HomeLoan loan = budget.SetUpHomeLoan(Setup() with { MonthlyFee = new NewHomeLoanLine() }, Members, May).Value;

        foreach (LineId line in new[] { loan.InterestLineId, loan.CapitalLineId, loan.MonthlyFeeLineId!.Value })
        {
            budget.RemoveLine(line, false, false).Error.ShouldBeOfType<LineInUseError>().Message.ShouldStartWith("The home loan uses ");
        }

        budget.RemoveHomeLoan(May);

        budget.RemoveLine(loan.InterestLineId, false, false).IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void RemovingTheLoanKeepsItsLinesWithWhatTheyPlanAsTypedAmounts()
    {
        BudgetAggregate budget = NewBudget();
        HomeLoan loan = budget.SetUpHomeLoan(Setup(), Members, May).Value;
        budget.Override(loan.CapitalLineId, 7, Rand(5_000), May);
        List<decimal> before = [.. Enumerable.Range(1, 12).SelectMany(m => new[] { Planned(budget, loan.InterestLineId, m), Planned(budget, loan.CapitalLineId, m) })];

        budget.RemoveHomeLoan(May).IsSuccess.ShouldBeTrue();

        budget.HomeLoan.ShouldBeNull();
        budget.HomeLoanMonths(May).ShouldBeEmpty();
        Enumerable.Range(1, 12).SelectMany(m => new[] { Planned(budget, loan.InterestLineId, m), Planned(budget, loan.CapitalLineId, m) }).ShouldBe(before);
        budget.DomainEvents.OfType<HomeLoanRemovedEvent>().ShouldHaveSingleItem();
        budget.Commit(6, [new LineAmount(loan.InterestLineId, Rand(100))], May).IsSuccess.ShouldBeTrue();
        budget.RemoveHomeLoan(May).Error.ShouldBeOfType<HomeLoanNotFoundError>();
    }

    [Test]
    public void ACopiedBudgetHasNoLoanAndItsLinesStartFromWhatTheyPlannedInDecember()
    {
        BudgetAggregate budget = NewBudget();
        HomeLoan loan = budget.SetUpHomeLoan(Setup(), Members, May).Value;
        budget.Override(loan.InterestLineId, 12, Rand(1), May);
        decimal december = budget.HomeLoanMonths(May)[^1].CalculatedInterest.Amount;

        BudgetAggregate next = budget.CopyToNextYear().Value;

        next.HomeLoan.ShouldBeNull();
        next.Lines.Single(l => l.CopiedFromLineId == loan.InterestLineId).PlannedAmounts.ShouldAllBe(p => p.Amount.Amount == december);
        next.Commit(1, [new LineAmount(next.Lines.First().Id, Rand(1))], May).IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void TheTwoLinesStopFollowingInflationAndCannotFollowIt()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", null).Value;
        Line bond = budget.AddLine(
            new NewLine(home.Id, "Bond", LineDirection.Expense, LineType.Fixed, [new Payer(Wilma, 100)], Beneficiary.Household),
            Members,
            new HashSet<BeneficiaryTagId>()).Value;
        budget.FollowInflation(bond.Id, true).IsSuccess.ShouldBeTrue();

        HomeLoan loan = budget.SetUpHomeLoan(
            Setup() with { Interest = new ExistingHomeLoanLine(bond.Id), MonthlyFee = new NewHomeLoanLine(Rand(69)) }, Members, May).Value;

        bond.FollowsInflation.ShouldBeFalse();
        budget.FollowInflation(loan.InterestLineId, true).Error.ShouldBeOfType<LineCannotFollowInflationError>();
        budget.FollowInflation(loan.CapitalLineId, true).Error.ShouldBeOfType<LineCannotFollowInflationError>();
        budget.CopyToNextYear(inflationLines: [loan.CapitalLineId]).Error.ShouldBeOfType<LineCannotFollowInflationError>();
        budget.PreviewInflation(5m).ShouldHaveSingleItem().Line.Name.ShouldBe("Bank's monthly fee");
    }

    [Test]
    public void TheAgentMakesNoSuggestionsForTheTwoLines()
    {
        BudgetAggregate budget = NewBudget();
        HomeLoan loan = budget.SetUpHomeLoan(Setup(), Members, May).Value;
        Finding finding = new(loan.InterestLineId, "Interest", LineDirection.Expense, SuggestionTrigger.FixedAmountChanged, VarianceBand.NotKnown, "It differs.");
        ProposalCheck check = new(budget, May, MemberActuals.None, new Dictionary<UserId, string> { [Wilma] = "Wilma" });

        budget.Follow(finding, Actuals.None, May).Value.Outcome.ShouldBe(SuggestionOutcome.NothingToFollow);
        budget.Suggest(loan.CapitalLineId, SuggestionTrigger.FixedAmountChanged, finding.Band, "Cut", "Reason").Error.ShouldBeOfType<SuggestionNotAllowedError>();
        check.Follow(loan.InterestLineId, 6, "Follow.").Error.Reason.ShouldBe(RefusalReason.HomeLoanLine);
        budget.Proposals.ShouldBeEmpty();
    }

    [Test]
    public void TheRentalUnitsShareGoesOnTheInterestAndTheInsuranceOnTheHouseOnly()
    {
        RentalUnitId cottage = RentalUnitId.NewId();
        BudgetAggregate budget = NewBudget();

        HomeLoan loan = budget.SetUpHomeLoan(
            Setup() with
            {
                HomeownersInsurance = new NewHomeLoanLine(Rand(1_000)),
                MonthlyFee = new NewHomeLoanLine(Rand(69)),
                RentalShare = new HomeLoanRentalShare(cottage, 30m)
            },
            Members,
            May,
            new HashSet<RentalUnitId> { cottage }).Value;

        foreach (LineId shared in new[] { loan.InterestLineId, loan.HomeownersInsuranceLineId!.Value })
        {
            budget.Lines.Single(l => l.Id == shared).RentalShares.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
                share => share.RentalUnitId.ShouldBe(cottage),
                share => share.Percent.ShouldBe(30m),
                share => share.FromMonth.ShouldBe(5));
        }

        budget.Lines.Where(l => l.Id != loan.InterestLineId && l.Id != loan.HomeownersInsuranceLineId)
            .ShouldAllBe(line => line.RentalShares.Count == 0);
    }

    [Test]
    public void AWrongRentalShareIsRefused()
    {
        ShouldRefuse<InvalidRentalShareError>(Setup() with { RentalShare = new HomeLoanRentalShare(RentalUnitId.NewId(), 101m) });
        ShouldRefuse<RentalUnitNotFoundError>(Setup() with { RentalShare = new HomeLoanRentalShare(RentalUnitId.NewId(), 30m) });
    }

    [Test]
    public void TheMonthsItCanBeOwedAtRunFromLastDecemberToTheCurrentOne()
    {
        NewBudget().HomeLoanStartMonths(new DateOnly(2027, 3, 1)).Value
            .ShouldBe([new(2026, 12, 1), new(2027, 1, 1), new(2027, 2, 1), new(2027, 3, 1)]);
        NewBudget().HomeLoanStartMonths(new DateOnly(2026, 11, 1)).IsFailure.ShouldBeTrue();
        NewBudget().HomeLoanStartMonths(new DateOnly(2028, 1, 1)).IsFailure.ShouldBeTrue();
    }

    private static TError ShouldRefuse<TError>(HomeLoanSetup setup)
        where TError : BudgetError
    {
        BudgetAggregate budget = NewBudget();

        TError error = budget.SetUpHomeLoan(setup, Members, May).Error.ShouldBeOfType<TError>();

        budget.HomeLoan.ShouldBeNull();
        budget.Categories.ShouldBeEmpty();
        budget.Lines.ShouldBeEmpty();
        return error;
    }

    private static BudgetAggregate NewBudget() => BudgetAggregate.Create(2027).Value;

    private static HomeLoanSetup Setup() => new(
        Rand(1_000_000),
        April,
        240,
        [Rate(2027, 1, 1, 10.5m)],
        new NewHomeLoanLine(),
        new NewHomeLoanLine(),
        null,
        null,
        null,
        null,
        [new Payer(Wilma, 100)]);

    private static Dated<InterestRate> Rate(int year, int month, int day, decimal percent) =>
        new(InterestRate.Create(percent).Value, new DateOnly(year, month, day));

    private static Line AddLine(
        BudgetAggregate budget,
        string name,
        LineDirection direction = LineDirection.Expense,
        LineType type = LineType.Fixed,
        bool takesPayments = true,
        PayslipId? payslip = null,
        Category? category = null) => budget.AddLine(
        new NewLine(
            (category ?? budget.Categories.FirstOrDefault(c => c.Name == "Bank") ?? budget.AddCategory("Bank", null).Value).Id,
            name,
            direction,
            type,
            [new Payer(Wilma, 100)],
            Beneficiary.Household,
            TakesPayments: takesPayments,
            PayslipId: payslip,
            PayslipKind: payslip is null ? null : PayslipKind.Tax),
        Members,
        new HashSet<BeneficiaryTagId>()).Value;

    private static IEnumerable<string> LinesUnder(BudgetAggregate budget, string category) =>
        budget.Lines.Where(l => l.CategoryId == budget.Categories.Single(c => c.Name == category).Id).Select(l => l.Name);

    private static decimal Planned(BudgetAggregate budget, LineId lineId, int month) =>
        budget.Lines.Single(l => l.Id == lineId).PlannedAmounts.FirstOrDefault(p => p.Month == month)?.Amount.Amount ?? 0m;

    private static decimal Previewed(PlanPreview preview, LineId lineId, int month) =>
        preview.Lines.Single(l => l.Id == lineId).Months[month - 1].Amount.Amount;

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;
}
