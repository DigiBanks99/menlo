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
/// Staging changes into a proposal and taking them out, with the current month pinned. A staged change never touches
/// the plan.
/// </summary>
public sealed class BudgetProposalChangeTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly DateOnly May2027 = new(2027, 5, 1);

    // ---- dated changes

    [Test]
    public void ADatedChangeIsStagedIntoTheProposalAndLeavesThePlanAlone()
    {
        Fixture f = NewFixture();
        decimal[] before = Planned(f.Water);

        Result<ProposalChange, BudgetError> result = f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(900));

        ItShouldKeepItInTheProposal();
        ItShouldLeaveTheLineWithoutChanges();
        ItShouldLeaveThePlannedAmountsAsTheyWere();
        ItShouldAnnounceIt();

        void ItShouldKeepItInTheProposal() => f.Proposal.Changes.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            c => c.Id.ShouldBe(result.Value.Id),
            c => c.Kind.ShouldBe(ProposalChangeKind.DatedChange),
            c => c.LineId.ShouldBe(f.Water.Id),
            c => c.Month.ShouldBe(6),
            c => c.Amount!.Value.Amount.ShouldBe(900m));

        void ItShouldLeaveTheLineWithoutChanges() => f.Water.Changes.Select(c => (c.Month, c.Amount.Amount))
            .ShouldBe([(1, 500m)]);

        void ItShouldLeaveThePlannedAmountsAsTheyWere() => Planned(f.Water).ShouldBe(before);

        void ItShouldAnnounceIt() => f.Budget.DomainEvents.OfType<ProposalChangeStagedEvent>().ShouldHaveSingleItem()
            .ShouldSatisfyAllConditions(
                e => e.BudgetId.ShouldBe(f.Budget.Id),
                e => e.ProposalId.ShouldBe(f.Proposal.Id),
                e => e.ProposalChangeId.ShouldBe(result.Value.Id));
    }

    [Test]
    public void ADatedChangeCanStartBeforeTheCurrentMonth()
    {
        Fixture f = NewFixture();

        Result<ProposalChange, BudgetError> result = f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 2, Rand(900));

        result.IsSuccess.ShouldBeTrue();
        result.Value.Month.ShouldBe(2);
    }

    [Test]
    public void StagingTheSameLineAndMonthAgainReplacesTheAmountAndKeepsTheChange()
    {
        Fixture f = NewFixture();
        ProposalChange first = f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(900)).Value;

        Result<ProposalChange, BudgetError> again = f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(950));

        again.Value.Id.ShouldBe(first.Id);
        f.Proposal.Changes.ShouldHaveSingleItem().Amount!.Value.Amount.ShouldBe(950m);
    }

    [Test]
    public void ADifferentMonthOrLineIsAnotherChange()
    {
        Fixture f = NewFixture();

        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(900));
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 9, Rand(950));
        f.Budget.StageDatedChange(f.Proposal.Id, f.Rates.Id, 6, Rand(400));

        f.Proposal.Changes.Count.ShouldBe(3);
    }

    [Test]
    public void ChangesComeInTheOrderTheyWereStaged()
    {
        Fixture f = NewFixture();

        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 9, Rand(950));
        f.Budget.StageDatedChange(f.Proposal.Id, f.Rates.Id, 6, Rand(400));
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(900));

        f.Proposal.Changes.Select(c => (c.LineId, c.Month)).ShouldBe(
            [(f.Water.Id, 9), (f.Rates.Id, 6), (f.Water.Id, 6)]);
    }

    [Test]
    [Arguments(0)]
    [Arguments(13)]
    [Arguments(-1)]
    public void ADatedChangeNeedsAMonthOfTheYear(int month)
    {
        Fixture f = NewFixture();

        Result<ProposalChange, BudgetError> result = f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, month, Rand(900));

        result.Error.ShouldBeOfType<InvalidMonthError>().Month.ShouldBe(month);
        ItShouldStageAndAnnounceNothing(f);
    }

    [Test]
    public void ADatedChangeCantBeBelowZero()
    {
        Fixture f = NewFixture();

        Result<ProposalChange, BudgetError> result = f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(-1));

        result.Error.ShouldBeOfType<InvalidProposalChangeError>();
        ItShouldStageAndAnnounceNothing(f);
    }

    [Test]
    public void ADatedChangeToZeroIsAllowedSinceItEndsALine()
    {
        Fixture f = NewFixture();

        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(0)).IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void AnEventLineHasNoBaselineForADatedChange()
    {
        Fixture f = NewFixture();

        Result<ProposalChange, BudgetError> result = f.Budget.StageDatedChange(f.Proposal.Id, f.Service.Id, 6, Rand(900));

        result.Error.ShouldBeOfType<InvalidProposalChangeError>();
        ItShouldStageAndAnnounceNothing(f);
    }

    [Test]
    public void ADatedChangeNeedsALineOfTheBudget()
    {
        Fixture f = NewFixture();
        LineId stranger = LineId.NewId();

        Result<ProposalChange, BudgetError> result = f.Budget.StageDatedChange(f.Proposal.Id, stranger, 6, Rand(900));

        result.Error.ShouldBeOfType<LineNotFoundError>().LineId.ShouldBe(stranger);
        ItShouldStageAndAnnounceNothing(f);
    }

    [Test]
    public void ALineOfAnotherBudgetCantBeChanged()
    {
        Fixture f = NewFixture();
        BudgetAggregate other = BudgetAggregate.Create(2028).Value;
        Line foreign = AddLine(other, "Theirs", LineType.Fixed);

        Result<ProposalChange, BudgetError> result = f.Budget.StageDatedChange(f.Proposal.Id, foreign.Id, 6, Rand(900));

        result.Error.ShouldBeOfType<LineNotFoundError>();
        ItShouldStageAndAnnounceNothing(f);
    }

    [Test]
    public void AChangeNeedsAProposalOfTheBudget()
    {
        Fixture f = NewFixture();
        BudgetAggregate other = BudgetAggregate.Create(2028).Value;
        Proposal foreign = other.CreateProposal("Theirs").Value;
        ProposalId missing = ProposalId.NewId();

        Result<ProposalChange, BudgetError>[] results =
        [
            f.Budget.StageDatedChange(missing, f.Water.Id, 6, Rand(900)),
            f.Budget.StageDatedChange(foreign.Id, f.Water.Id, 6, Rand(900)),
            f.Budget.StageEventAmount(missing, f.Service.Id, 9, Rand(900), May2027),
            f.Budget.StageConditionalChange(missing, f.Water.Id, f.School.Id, 10m, null),
            f.Budget.StageNewLine(missing, NewLineIn(f, "Gym"), Members, Tags)
        ];

        results.ShouldAllBe(r => r.Error is ProposalNotFoundError);
        foreign.Changes.ShouldBeEmpty();
        ItShouldStageAndAnnounceNothing(f);
    }

    // ---- event amounts

    [Test]
    public void AnEventAmountIsStagedAndTheEventLineStillPlansR0()
    {
        Fixture f = NewFixture();

        Result<ProposalChange, BudgetError> result = f.Budget.StageEventAmount(f.Proposal.Id, f.Service.Id, 9, Rand(2400), May2027);

        result.Value.ShouldSatisfyAllConditions(
            c => c.Kind.ShouldBe(ProposalChangeKind.EventAmount),
            c => c.LineId.ShouldBe(f.Service.Id),
            c => c.Month.ShouldBe(9),
            c => c.Amount!.Value.Amount.ShouldBe(2400m));
        f.Service.EventAmounts.ShouldBeEmpty();
        Planned(f.Service).ShouldAllBe(amount => amount == 0m);
    }

    [Test]
    public void StagingAnEventAmountInTheSameMonthAgainReplacesIt()
    {
        Fixture f = NewFixture();
        ProposalChange first = f.Budget.StageEventAmount(f.Proposal.Id, f.Service.Id, 9, Rand(2400), May2027).Value;

        ProposalChange again = f.Budget.StageEventAmount(f.Proposal.Id, f.Service.Id, 9, Rand(1800), May2027).Value;

        again.Id.ShouldBe(first.Id);
        f.Proposal.Changes.ShouldHaveSingleItem().Amount!.Value.Amount.ShouldBe(1800m);
    }

    [Test]
    public void AnEventAmountCantBeStagedInAFrozenMonth()
    {
        Fixture f = NewFixture();

        Result<ProposalChange, BudgetError> result = f.Budget.StageEventAmount(f.Proposal.Id, f.Service.Id, 4, Rand(2400), May2027);

        result.Error.ShouldBeOfType<EventAmountMonthFrozenError>().Month.ShouldBe(4);
        ItShouldStageAndAnnounceNothing(f);
    }

    [Test]
    public void AnEventAmountCanBeStagedInTheCurrentMonth()
    {
        Fixture f = NewFixture();

        f.Budget.StageEventAmount(f.Proposal.Id, f.Service.Id, 5, Rand(2400), May2027).IsSuccess.ShouldBeTrue();
    }

    [Test]
    [Arguments(0)]
    [Arguments(13)]
    public void AnEventAmountNeedsAMonthOfTheYear(int month)
    {
        Fixture f = NewFixture();

        Result<ProposalChange, BudgetError> result = f.Budget.StageEventAmount(f.Proposal.Id, f.Service.Id, month, Rand(2400), May2027);

        result.Error.ShouldBeOfType<InvalidMonthError>();
        ItShouldStageAndAnnounceNothing(f);
    }

    [Test]
    public void AnEventAmountCantBeBelowZero()
    {
        Fixture f = NewFixture();

        Result<ProposalChange, BudgetError> result = f.Budget.StageEventAmount(f.Proposal.Id, f.Service.Id, 9, Rand(-5), May2027);

        result.Error.ShouldBeOfType<InvalidEventAmountError>();
        ItShouldStageAndAnnounceNothing(f);
    }

    [Test]
    public void OnlyAnEventLineTakesAnEventAmount()
    {
        Fixture f = NewFixture();

        Result<ProposalChange, BudgetError> result = f.Budget.StageEventAmount(f.Proposal.Id, f.Water.Id, 9, Rand(2400), May2027);

        result.Error.ShouldBeOfType<NotAnEventLineError>();
        ItShouldStageAndAnnounceNothing(f);
    }

    [Test]
    public void AnEventAmountNeedsALineOfTheBudget()
    {
        Fixture f = NewFixture();

        Result<ProposalChange, BudgetError> result = f.Budget.StageEventAmount(f.Proposal.Id, LineId.NewId(), 9, Rand(2400), May2027);

        result.Error.ShouldBeOfType<LineNotFoundError>();
        ItShouldStageAndAnnounceNothing(f);
    }

    // ---- conditional changes

    [Test]
    public void AConditionalChangeByPercentIsStagedAndLeavesTheLineAlone()
    {
        Fixture f = NewFixture();

        Result<ProposalChange, BudgetError> result = f.Budget.StageConditionalChange(f.Proposal.Id, f.Water.Id, f.School.Id, 10m, null);

        result.Value.ShouldSatisfyAllConditions(
            c => c.Kind.ShouldBe(ProposalChangeKind.ConditionalChange),
            c => c.LineId.ShouldBe(f.Water.Id),
            c => c.TriggerId.ShouldBe(f.School.Id),
            c => c.Percent.ShouldBe(10m),
            c => c.Amount.ShouldBeNull());
        f.Water.ConditionalChanges.ShouldBeEmpty();
    }

    [Test]
    public void AConditionalChangeByAmountCanFall()
    {
        Fixture f = NewFixture();

        Result<ProposalChange, BudgetError> result = f.Budget.StageConditionalChange(f.Proposal.Id, f.Water.Id, f.School.Id, null, Rand(-50));

        result.Value.ShouldSatisfyAllConditions(
            c => c.Amount!.Value.Amount.ShouldBe(-50m),
            c => c.Percent.ShouldBeNull());
    }

    [Test]
    public void ALineCanHaveSeveralConditionalChangesOnTheSameTrigger()
    {
        Fixture f = NewFixture();

        f.Budget.StageConditionalChange(f.Proposal.Id, f.Water.Id, f.School.Id, 10m, null);
        f.Budget.StageConditionalChange(f.Proposal.Id, f.Water.Id, f.School.Id, 5m, null);

        f.Proposal.Changes.Count.ShouldBe(2);
    }

    [Test]
    public void AConditionalChangeIsAPercentageOrAnAmountNotBothAndNotNeither()
    {
        Fixture f = NewFixture();

        Result<ProposalChange, BudgetError> both = f.Budget.StageConditionalChange(f.Proposal.Id, f.Water.Id, f.School.Id, 10m, Rand(50));
        Result<ProposalChange, BudgetError> neither = f.Budget.StageConditionalChange(f.Proposal.Id, f.Water.Id, f.School.Id, null, null);

        both.Error.ShouldBeOfType<InvalidConditionalChangeError>();
        neither.Error.ShouldBeOfType<InvalidConditionalChangeError>();
        ItShouldStageAndAnnounceNothing(f);
    }

    [Test]
    public void AConditionalChangeCantTakeALineBelowZero()
    {
        Fixture f = NewFixture();

        Result<ProposalChange, BudgetError> result = f.Budget.StageConditionalChange(f.Proposal.Id, f.Water.Id, f.School.Id, -100.01m, null);

        result.Error.ShouldBeOfType<InvalidConditionalChangeError>();
        ItShouldStageAndAnnounceNothing(f);
    }

    [Test]
    public void AConditionalChangeOfMinus100PercentIsAllowed()
    {
        Fixture f = NewFixture();

        f.Budget.StageConditionalChange(f.Proposal.Id, f.Water.Id, f.School.Id, -100m, null).IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void AConditionalChangeNeedsATriggerOfTheBudget()
    {
        Fixture f = NewFixture();
        TriggerId stranger = TriggerId.NewId();

        Result<ProposalChange, BudgetError> result = f.Budget.StageConditionalChange(f.Proposal.Id, f.Water.Id, stranger, 10m, null);

        result.Error.ShouldBeOfType<TriggerNotFoundError>().TriggerId.ShouldBe(stranger);
        ItShouldStageAndAnnounceNothing(f);
    }

    [Test]
    public void AConditionalChangeNeedsALineOfTheBudget()
    {
        Fixture f = NewFixture();

        Result<ProposalChange, BudgetError> result = f.Budget.StageConditionalChange(f.Proposal.Id, LineId.NewId(), f.School.Id, 10m, null);

        result.Error.ShouldBeOfType<LineNotFoundError>();
        ItShouldStageAndAnnounceNothing(f);
    }

    // ---- new lines

    [Test]
    public void ANewLineIsStagedAndNotAddedToTheBudget()
    {
        Fixture f = NewFixture();
        int lines = f.Budget.Lines.Count;

        Result<ProposalChange, BudgetError> result = f.Budget.StageNewLine(f.Proposal.Id, NewLineIn(f, "  Gym  "), Members, Tags);

        ItShouldKeepTheLineInTheProposalOnly();
        ItShouldBeKnownByTheChangeId();

        void ItShouldKeepTheLineInTheProposalOnly()
        {
            f.Budget.Lines.Count.ShouldBe(lines);
            result.Value.ShouldSatisfyAllConditions(
                c => c.Kind.ShouldBe(ProposalChangeKind.NewLine),
                c => c.LineName.ShouldBe("Gym"),
                c => c.CategoryId.ShouldBe(f.Home.Id),
                c => c.Direction.ShouldBe(LineDirection.Expense),
                c => c.LineType.ShouldBe(LineType.Fixed),
                c => c.Payers.ShouldBe([new Payer(Wilma, 100)]),
                c => c.Beneficiary.ShouldBe(Beneficiary.Household),
                c => c.LineId.ShouldBeNull());
        }

        void ItShouldBeKnownByTheChangeId() => result.Value.NewLineId.ShouldBe(new LineId(result.Value.Id.Value));
    }

    [Test]
    public void AChangeCanNameANewLineStagedInTheSameProposal()
    {
        Fixture f = NewFixture();
        ProposalChange gym = f.Budget.StageNewLine(f.Proposal.Id, NewLineIn(f, "Gym"), Members, Tags).Value;
        ProposalChange concert = f.Budget.StageNewLine(
            f.Proposal.Id, NewLineIn(f, "Concert") with { LineType = LineType.Event }, Members, Tags).Value;

        Result<ProposalChange, BudgetError> dated = f.Budget.StageDatedChange(f.Proposal.Id, gym.NewLineId!.Value, 6, Rand(450));
        Result<ProposalChange, BudgetError> conditional = f.Budget.StageConditionalChange(
            f.Proposal.Id, gym.NewLineId!.Value, f.School.Id, 10m, null);
        Result<ProposalChange, BudgetError> eventAmount = f.Budget.StageEventAmount(
            f.Proposal.Id, concert.NewLineId!.Value, 9, Rand(900), May2027);

        new[] { dated.IsSuccess, conditional.IsSuccess, eventAmount.IsSuccess }.ShouldAllBe(ok => ok);
        f.Proposal.Changes.Count.ShouldBe(5);
    }

    [Test]
    public void ANewLineStagedInAnotherProposalCantBeNamed()
    {
        Fixture f = NewFixture();
        Proposal other = f.Budget.CreateProposal("Other").Value;
        ProposalChange gym = f.Budget.StageNewLine(other.Id, NewLineIn(f, "Gym"), Members, Tags).Value;

        Result<ProposalChange, BudgetError> result = f.Budget.StageDatedChange(f.Proposal.Id, gym.NewLineId!.Value, 6, Rand(450));

        result.Error.ShouldBeOfType<LineNotFoundError>();
        f.Proposal.Changes.ShouldBeEmpty();
    }

    [Test]
    public void ANewEventLineHasNoBaselineEitherAndANewFixedLineTakesNoEventAmount()
    {
        Fixture f = NewFixture();
        ProposalChange gym = f.Budget.StageNewLine(f.Proposal.Id, NewLineIn(f, "Gym"), Members, Tags).Value;
        ProposalChange concert = f.Budget.StageNewLine(
            f.Proposal.Id, NewLineIn(f, "Concert") with { LineType = LineType.Event }, Members, Tags).Value;

        Result<ProposalChange, BudgetError> dated = f.Budget.StageDatedChange(f.Proposal.Id, concert.NewLineId!.Value, 6, Rand(450));
        Result<ProposalChange, BudgetError> eventAmount = f.Budget.StageEventAmount(
            f.Proposal.Id, gym.NewLineId!.Value, 9, Rand(900), May2027);

        dated.Error.ShouldBeOfType<InvalidProposalChangeError>();
        eventAmount.Error.ShouldBeOfType<NotAnEventLineError>();
        f.Proposal.Changes.Count.ShouldBe(2);
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("   ")]
    public void ANewLineNeedsAName(string? name)
    {
        Fixture f = NewFixture();

        Result<ProposalChange, BudgetError> result = f.Budget.StageNewLine(f.Proposal.Id, NewLineIn(f, name), Members, Tags);

        result.Error.ShouldBeOfType<InvalidLineNameError>();
        ItShouldStageAndAnnounceNothing(f);
    }

    [Test]
    public void ANewLineNeedsADirectionAndALineType()
    {
        Fixture f = NewFixture();

        Result<ProposalChange, BudgetError> noDirection = f.Budget.StageNewLine(
            f.Proposal.Id, NewLineIn(f, "Gym") with { Direction = null }, Members, Tags);
        Result<ProposalChange, BudgetError> noType = f.Budget.StageNewLine(
            f.Proposal.Id, NewLineIn(f, "Gym") with { LineType = null }, Members, Tags);

        noDirection.Error.ShouldBeOfType<InvalidLineDirectionError>();
        noType.Error.ShouldBeOfType<InvalidLineTypeError>();
        ItShouldStageAndAnnounceNothing(f);
    }

    [Test]
    public void ANewLinesPayersMustAddUpTo100()
    {
        Fixture f = NewFixture();

        Result<ProposalChange, BudgetError> result = f.Budget.StageNewLine(
            f.Proposal.Id, NewLineIn(f, "Gym") with { Payers = [new Payer(Wilma, 60)] }, Members, Tags);

        result.Error.ShouldBeOfType<InvalidPayersError>();
        ItShouldStageAndAnnounceNothing(f);
    }

    [Test]
    public void ANewLineNeedsAPayerWhoIsAMember()
    {
        Fixture f = NewFixture();
        UserId stranger = UserId.NewId();

        Result<ProposalChange, BudgetError> result = f.Budget.StageNewLine(
            f.Proposal.Id, NewLineIn(f, "Gym") with { Payers = [new Payer(stranger, 100)] }, Members, Tags);

        result.Error.ShouldBeOfType<PayerNotAMemberError>().UserId.ShouldBe(stranger);
        ItShouldStageAndAnnounceNothing(f);
    }

    [Test]
    public void ANewLineNeedsABeneficiaryTagThatExists()
    {
        Fixture f = NewFixture();

        Result<ProposalChange, BudgetError> result = f.Budget.StageNewLine(
            f.Proposal.Id, NewLineIn(f, "Gym") with { Beneficiary = Beneficiary.ForTag(BeneficiaryTagId.NewId()) }, Members, Tags);

        result.Error.ShouldBeOfType<BeneficiaryTagNotFoundError>();
        ItShouldStageAndAnnounceNothing(f);
    }

    [Test]
    public void ANewLineNeedsALowestLevelCategoryOfTheBudget()
    {
        Fixture f = NewFixture();
        Category parent = f.Budget.AddCategory("Leisure", null).Value;
        f.Budget.AddCategory("Outings", parent.Id);
        f.Budget.ClearDomainEvents();

        Result<ProposalChange, BudgetError> missing = f.Budget.StageNewLine(
            f.Proposal.Id, NewLineIn(f, "Gym") with { CategoryId = CategoryId.NewId() }, Members, Tags);
        Result<ProposalChange, BudgetError> notLowest = f.Budget.StageNewLine(
            f.Proposal.Id, NewLineIn(f, "Gym") with { CategoryId = parent.Id }, Members, Tags);

        missing.Error.ShouldBeOfType<CategoryNotFoundError>();
        notLowest.Error.ShouldBeOfType<CategoryNotLowestLevelError>();
        ItShouldStageAndAnnounceNothing(f);
    }

    [Test]
    public void APayslipLineOrAUtilityRecoveryLineCantBeProposed()
    {
        Fixture f = NewFixture();

        Result<ProposalChange, BudgetError> payslip = f.Budget.StageNewLine(
            f.Proposal.Id, NewLineIn(f, "Bonus") with { PayslipId = PayslipId.NewId(), PayslipKind = PayslipKind.Earning }, Members, Tags);
        Result<ProposalChange, BudgetError> kindOnly = f.Budget.StageNewLine(
            f.Proposal.Id, NewLineIn(f, "Bonus") with { PayslipKind = PayslipKind.Earning }, Members, Tags);
        Result<ProposalChange, BudgetError> recovery = f.Budget.StageNewLine(
            f.Proposal.Id,
            NewLineIn(f, "Recovery") with { Direction = LineDirection.Income, RentalUnitId = RentalUnitId.NewId() },
            Members,
            Tags);

        new[] { payslip, kindOnly, recovery }.ShouldAllBe(r => r.Error is InvalidProposalChangeError);
        ItShouldStageAndAnnounceNothing(f);
    }

    // ---- taking a change out

    [Test]
    public void TakingAChangeOutRemovesItFromTheProposalOnly()
    {
        Fixture f = NewFixture();
        ProposalChange keep = f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(900)).Value;
        ProposalChange dismiss = f.Budget.StageDatedChange(f.Proposal.Id, f.Rates.Id, 6, Rand(400)).Value;
        decimal[] before = Planned(f.Water);
        f.Budget.ClearDomainEvents();

        UnitResult<BudgetError> result = f.Budget.TakeOutProposalChange(f.Proposal.Id, dismiss.Id);

        result.IsSuccess.ShouldBeTrue();
        f.Proposal.Changes.ShouldHaveSingleItem().Id.ShouldBe(keep.Id);
        f.Budget.Proposals.ShouldHaveSingleItem();
        Planned(f.Water).ShouldBe(before);
        f.Budget.DomainEvents.OfType<ProposalChangeTakenOutEvent>().ShouldHaveSingleItem()
            .ProposalChangeId.ShouldBe(dismiss.Id);
    }

    [Test]
    public void TakingANewLineOutTakesOutTheChangesStagedToItAndNoOthers()
    {
        Fixture f = NewFixture();
        ProposalChange gym = f.Budget.StageNewLine(f.Proposal.Id, NewLineIn(f, "Gym"), Members, Tags).Value;
        f.Budget.StageDatedChange(f.Proposal.Id, gym.NewLineId!.Value, 6, Rand(450));
        f.Budget.StageConditionalChange(f.Proposal.Id, gym.NewLineId!.Value, f.School.Id, 10m, null);
        ProposalChange water = f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(900)).Value;

        UnitResult<BudgetError> result = f.Budget.TakeOutProposalChange(f.Proposal.Id, gym.Id);

        result.IsSuccess.ShouldBeTrue();
        f.Proposal.Changes.ShouldHaveSingleItem().Id.ShouldBe(water.Id);
    }

    [Test]
    public void ARefusedTakeOutChangesNothing()
    {
        Fixture f = NewFixture();
        ProposalChange change = f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(900)).Value;
        Proposal other = f.Budget.CreateProposal("Other").Value;
        f.Budget.ClearDomainEvents();
        ProposalChangeId missing = ProposalChangeId.NewId();

        UnitResult<BudgetError> noProposal = f.Budget.TakeOutProposalChange(ProposalId.NewId(), change.Id);
        UnitResult<BudgetError> noChange = f.Budget.TakeOutProposalChange(f.Proposal.Id, missing);
        UnitResult<BudgetError> inAnother = f.Budget.TakeOutProposalChange(other.Id, change.Id);

        noProposal.Error.ShouldBeOfType<ProposalNotFoundError>();
        noChange.Error.ShouldBeOfType<ProposalChangeNotFoundError>().ProposalChangeId.ShouldBe(missing);
        inAnother.Error.ShouldBeOfType<ProposalChangeNotFoundError>();
        f.Proposal.Changes.ShouldHaveSingleItem().Id.ShouldBe(change.Id);
        f.Budget.DomainEvents.OfType<ProposalChangeTakenOutEvent>().ShouldBeEmpty();
    }

    [Test]
    public void ADismissedProposalTakesItsChangesWithIt()
    {
        Fixture f = NewFixture();
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(900));

        f.Budget.DismissProposal(f.Proposal.Id).IsSuccess.ShouldBeTrue();

        f.Budget.Proposals.ShouldBeEmpty();
        f.Water.Changes.ShouldHaveSingleItem();
    }

    // ---- what the rest of the budget does with staged changes

    [Test]
    public void ARemovedLineTakesTheChangesStagedToItOutOfEveryProposal()
    {
        Fixture f = NewFixture();
        Line spare = AddLine(f.Budget, "Spare", LineType.Fixed);
        Proposal other = f.Budget.CreateProposal("Other").Value;
        f.Budget.StageDatedChange(f.Proposal.Id, spare.Id, 6, Rand(900));
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(900));
        f.Budget.StageDatedChange(other.Id, spare.Id, 7, Rand(100));

        f.Budget.RemoveLine(spare.Id, hasPayments: false, hasFrozenPlannedAmount: false).IsSuccess.ShouldBeTrue();

        f.Proposal.Changes.ShouldHaveSingleItem().LineId.ShouldBe(f.Water.Id);
        other.Changes.ShouldBeEmpty();
    }

    [Test]
    public void ALineThatCantBeRemovedKeepsItsStagedChanges()
    {
        Fixture f = NewFixture();
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(900));

        UnitResult<BudgetError> result = f.Budget.RemoveLine(f.Water.Id, hasPayments: true, hasFrozenPlannedAmount: false);

        result.Error.ShouldBeOfType<LineInUseError>();
        f.Proposal.Changes.ShouldHaveSingleItem();
    }

    [Test]
    public void ATriggerAProposalFollowsCantBeRemoved()
    {
        Fixture f = NewFixture();
        f.Budget.StageConditionalChange(f.Proposal.Id, f.Water.Id, f.School.Id, 10m, null);

        UnitResult<BudgetError> result = f.Budget.RemoveTrigger(f.School.Id);

        result.Error.ShouldBeOfType<TriggerHasEffectsError>();
        f.Budget.Triggers.ShouldContain(f.School);
    }

    [Test]
    public void ATriggerCanBeRemovedOnceTheProposalNoLongerFollowsIt()
    {
        Fixture f = NewFixture();
        ProposalChange change = f.Budget.StageConditionalChange(f.Proposal.Id, f.Water.Id, f.School.Id, 10m, null).Value;
        f.Budget.TakeOutProposalChange(f.Proposal.Id, change.Id);

        f.Budget.RemoveTrigger(f.School.Id).IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void ACategoryAProposedLineSitsInCantBeRemoved()
    {
        Fixture f = NewFixture();
        Category leisure = f.Budget.AddCategory("Leisure", null).Value;
        ProposalChange gym = f.Budget.StageNewLine(
            f.Proposal.Id, NewLineIn(f, "Gym") with { CategoryId = leisure.Id }, Members, Tags).Value;

        UnitResult<BudgetError> refused = f.Budget.RemoveCategory(leisure.Id, hasUnsortedSplits: false);
        f.Budget.TakeOutProposalChange(f.Proposal.Id, gym.Id);
        UnitResult<BudgetError> allowed = f.Budget.RemoveCategory(leisure.Id, hasUnsortedSplits: false);

        refused.Error.ShouldBeOfType<CategoryNotEmptyError>();
        allowed.IsSuccess.ShouldBeTrue();
    }

    // ---- year copy

    [Test]
    public void YearCopyCarriesStagedChangesWithNextYearsLinesAndTriggers()
    {
        Fixture f = NewFixture();
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(900));
        f.Budget.StageEventAmount(f.Proposal.Id, f.Service.Id, 9, Rand(2400), May2027);
        f.Budget.StageConditionalChange(f.Proposal.Id, f.Water.Id, f.School.Id, 10m, null);

        BudgetAggregate next = f.Budget.CopyToNextYear(null, May2027).Value;

        Proposal copy = next.Proposals.ShouldHaveSingleItem();
        copy.Id.ShouldNotBe(f.Proposal.Id);
        copy.Changes.Select(c => c.Kind).ShouldBe(
            [ProposalChangeKind.DatedChange, ProposalChangeKind.EventAmount, ProposalChangeKind.ConditionalChange]);
        copy.Changes.Select(c => c.Id).ShouldAllBe(id => f.Proposal.Changes.All(old => old.Id != id));
        Line nextWater = next.Lines.Single(l => l.CopiedFromLineId == f.Water.Id);
        Line nextService = next.Lines.Single(l => l.CopiedFromLineId == f.Service.Id);
        Trigger nextSchool = next.Triggers.Single();
        copy.Changes[0].ShouldSatisfyAllConditions(
            c => c.LineId.ShouldBe(nextWater.Id),
            c => c.Month.ShouldBe(6),
            c => c.Amount!.Value.Amount.ShouldBe(900m));
        copy.Changes[1].ShouldSatisfyAllConditions(c => c.LineId.ShouldBe(nextService.Id), c => c.Month.ShouldBe(9));
        copy.Changes[2].ShouldSatisfyAllConditions(c => c.LineId.ShouldBe(nextWater.Id), c => c.TriggerId.ShouldBe(nextSchool.Id));
        f.Proposal.Changes.Count.ShouldBe(3);
        f.Proposal.Changes[0].LineId.ShouldBe(f.Water.Id);
    }

    [Test]
    public void YearCopyDismissesAChangeToATriggerThatHasHappened()
    {
        Fixture f = NewFixture();
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(900));
        f.Budget.StageConditionalChange(f.Proposal.Id, f.Water.Id, f.School.Id, 10m, null);
        f.Budget.RealizeTrigger(f.School.Id);

        BudgetAggregate next = f.Budget.CopyToNextYear(null, May2027).Value;

        next.Proposals.ShouldHaveSingleItem().Changes.ShouldHaveSingleItem().Kind.ShouldBe(ProposalChangeKind.DatedChange);
        f.Proposal.Changes.Count.ShouldBe(2);
    }

    [Test]
    public void YearCopyCarriesANewLineAndRepointsTheChangesStagedToIt()
    {
        Fixture f = NewFixture();
        ProposalChange gym = f.Budget.StageNewLine(f.Proposal.Id, NewLineIn(f, "Gym"), Members, Tags).Value;
        f.Budget.StageDatedChange(f.Proposal.Id, gym.NewLineId!.Value, 6, Rand(450));

        BudgetAggregate next = f.Budget.CopyToNextYear(null, May2027).Value;

        Proposal copy = next.Proposals.ShouldHaveSingleItem();
        ProposalChange nextGym = copy.Changes.Single(c => c.Kind == ProposalChangeKind.NewLine);
        ProposalChange nextDated = copy.Changes.Single(c => c.Kind == ProposalChangeKind.DatedChange);
        nextGym.Id.ShouldNotBe(gym.Id);
        nextGym.LineName.ShouldBe("Gym");
        nextGym.CategoryId.ShouldBe(next.Categories.Single(c => c.Name == "Home").Id);
        nextGym.Payers.ShouldBe([new Payer(Wilma, 100)]);
        nextDated.LineId.ShouldBe(nextGym.NewLineId);
        next.Lines.ShouldNotContain(l => l.Name == "Gym");
    }

    [Test]
    public void YearCopyOfAProposalWithoutChangesIsStillCarried()
    {
        Fixture f = NewFixture();

        BudgetAggregate next = f.Budget.CopyToNextYear(null, May2027).Value;

        next.Proposals.ShouldHaveSingleItem().Changes.ShouldBeEmpty();
    }

    // ---- helpers

    private static IReadOnlySet<UserId> Members { get; } = new HashSet<UserId> { Wilma };

    private static IReadOnlySet<BeneficiaryTagId> Tags { get; } = new HashSet<BeneficiaryTagId>();

    private static void ItShouldStageAndAnnounceNothing(Fixture f)
    {
        f.Proposal.Changes.ShouldBeEmpty();
        f.Budget.DomainEvents.OfType<ProposalChangeStagedEvent>().ShouldBeEmpty();
    }

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static decimal[] Planned(Line line)
    {
        decimal[] months = new decimal[12];
        foreach (PlannedAmount planned in line.PlannedAmounts)
        {
            months[planned.Month - 1] = planned.Amount.Amount;
        }

        return months;
    }

    private static NewLine NewLineIn(Fixture f, string? name) => new(
        f.Home.Id, name, LineDirection.Expense, LineType.Fixed, [new Payer(Wilma, 100)], Beneficiary.Household);

    private static Fixture NewFixture()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        Line water = AddLine(budget, "Water", LineType.Fixed);
        Line rates = AddLine(budget, "Rates", LineType.Fixed);
        Line service = AddLine(budget, "Car service", LineType.Event);
        budget.Commit(1, [new LineAmount(water.Id, Rand(500)), new LineAmount(rates.Id, Rand(300))], new DateOnly(2027, 1, 1));
        Trigger school = budget.AddTrigger("New school", 8, May2027).Value;
        Proposal proposal = budget.CreateProposal("Move to the new school").Value;
        budget.ClearDomainEvents();

        return new Fixture(budget, home, water, rates, service, school, proposal);
    }

    private static Line AddLine(BudgetAggregate budget, string name, LineType lineType)
    {
        Category home = budget.Categories.FirstOrDefault(c => c.Name == "Home") ?? budget.AddCategory("Home", null).Value;
        Line line = budget.AddLine(
            new NewLine(home.Id, name, LineDirection.Expense, lineType, [new Payer(Wilma, 100)], Beneficiary.Household),
            Members,
            Tags).Value;
        budget.ClearDomainEvents();
        return line;
    }

    private sealed record Fixture(
        BudgetAggregate Budget,
        Category Home,
        Line Water,
        Line Rates,
        Line Service,
        Trigger School,
        Proposal Proposal);
}
