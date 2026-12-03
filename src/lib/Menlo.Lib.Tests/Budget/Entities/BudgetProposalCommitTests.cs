using CSharpFunctionalExtensions;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget.Entities;

/// <summary>
/// Committing a proposal, with the current month pinned to May 2027: every change is applied from the current month as
/// one commit, and the proposal is deleted.
/// </summary>
public sealed class BudgetProposalCommitTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly DateOnly March2027 = new(2027, 3, 1);
    private static readonly DateOnly May2027 = new(2027, 5, 1);

    // ---- refusals

    [Test]
    public void AProposalTheBudgetDoesNotHaveIsNotFound()
    {
        Fixture f = NewFixture();
        ProposalId unknown = ProposalId.NewId();

        Result<IReadOnlyList<CommittedLine>, BudgetError> result = f.Budget.CommitProposal(unknown, May2027);

        result.Error.ShouldBeOfType<ProposalNotFoundError>().ProposalId.ShouldBe(unknown);
    }

    [Test]
    public void AYearWhoseMonthsAreAllFrozenIsRefused()
    {
        Fixture f = NewFixture();
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(900));
        f.Budget.ClearDomainEvents();

        Result<IReadOnlyList<CommittedLine>, BudgetError> result = f.Budget.CommitProposal(f.Proposal.Id, new DateOnly(2028, 1, 1));

        result.Error.ShouldBeOfType<ProposalYearFrozenError>().Year.ShouldBe(2027);
        ItShouldChangeNothing(f);
    }

    [Test]
    public void ADatedChangeToALineThatIsNowAnEventLineIsRefused()
    {
        Fixture f = NewFixture();
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(900));
        f.Budget.EditLine(f.Water.Id, new LineChanges(LineType: LineType.Event), Members, Tags);
        f.Budget.ClearDomainEvents();

        Result<IReadOnlyList<CommittedLine>, BudgetError> result = f.Budget.CommitProposal(f.Proposal.Id, May2027);

        result.Error.ShouldBeOfType<InvalidProposalChangeError>();
        ItShouldChangeNothing(f);
    }

    [Test]
    public void AnEventAmountForALineThatIsNoLongerAnEventLineIsRefused()
    {
        Fixture f = NewFixture();
        f.Budget.StageEventAmount(f.Proposal.Id, f.Service.Id, 9, Rand(2400), May2027);
        f.Budget.EditLine(f.Service.Id, new LineChanges(LineType: LineType.Fixed), Members, Tags);
        f.Budget.ClearDomainEvents();

        Result<IReadOnlyList<CommittedLine>, BudgetError> result = f.Budget.CommitProposal(f.Proposal.Id, May2027);

        result.Error.ShouldBeOfType<NotAnEventLineError>();
        ItShouldChangeNothing(f);
    }

    [Test]
    public void ARefusedCommitLeavesTheChangesBeforeTheBadOneUnapplied()
    {
        Fixture f = NewFixture();
        f.Budget.StageDatedChange(f.Proposal.Id, f.Rates.Id, 6, Rand(450));
        f.Budget.StageNewLine(f.Proposal.Id, NewLineIn(f.Home, "Garden service"), Members, Tags);
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(900));
        f.Budget.EditLine(f.Water.Id, new LineChanges(LineType: LineType.Event), Members, Tags);
        int lines = f.Budget.Lines.Count;
        f.Budget.ClearDomainEvents();

        f.Budget.CommitProposal(f.Proposal.Id, May2027).IsFailure.ShouldBeTrue();

        f.Budget.Lines.Count.ShouldBe(lines);
        Planned(f.Rates).ShouldAllBe(amount => amount == 300m);
        f.Budget.Proposals.ShouldHaveSingleItem().Changes.Count.ShouldBe(3);
    }

    // ---- what a commit applies

    [Test]
    public void ADatedChangeIsAppliedFromItsMonthAndTheProposalIsDeleted()
    {
        Fixture f = NewFixture();
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(900));
        f.Budget.ClearDomainEvents();

        IReadOnlyList<CommittedLine> committed = f.Budget.CommitProposal(f.Proposal.Id, May2027).Value;

        ItShouldPlanTheNewAmountFromJune();
        ItShouldReturnTheRecalculatedLine();
        ItShouldDeleteTheProposal();
        ItShouldRaiseOneCommit();

        void ItShouldPlanTheNewAmountFromJune()
        {
            Planned(f.Water).ShouldBe([500m, 500m, 500m, 500m, 500m, 900m, 900m, 900m, 900m, 900m, 900m, 900m]);
            f.Water.Changes.Select(c => (c.Month, c.Amount.Amount)).ShouldBe([(1, 500m), (6, 900m)]);
        }

        void ItShouldReturnTheRecalculatedLine() => committed.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            c => c.LineId.ShouldBe(f.Water.Id),
            c => c.Months.Select(m => m.Month).ShouldBe([5, 6, 7, 8, 9, 10, 11, 12]));

        void ItShouldDeleteTheProposal() => f.Budget.Proposals.ShouldBeEmpty();

        void ItShouldRaiseOneCommit() => f.Budget.DomainEvents.ShouldHaveSingleItem()
            .ShouldBeOfType<ProposalCommittedEvent>().ShouldSatisfyAllConditions(
                e => e.BudgetId.ShouldBe(f.Budget.Id),
                e => e.ProposalId.ShouldBe(f.Proposal.Id),
                e => e.FromMonth.ShouldBe(5),
                e => e.LineIds.ShouldBe([f.Water.Id]));
    }

    [Test]
    public void ADatedChangeStagedInAnEarlierMonthStartsInTheCurrentMonth()
    {
        Fixture f = NewFixture();
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 2, Rand(900));

        f.Budget.CommitProposal(f.Proposal.Id, May2027).IsSuccess.ShouldBeTrue();

        Planned(f.Water).ShouldBe([500m, 500m, 500m, 500m, 900m, 900m, 900m, 900m, 900m, 900m, 900m, 900m]);
        f.Water.Changes.Select(c => c.Month).ShouldBe([1, 5]);
    }

    [Test]
    public void OfTwoDatedChangesStagedBeforeTheCurrentMonthTheLaterMonthWins()
    {
        Fixture f = NewFixture();
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 3, Rand(800));
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 2, Rand(700));

        f.Budget.CommitProposal(f.Proposal.Id, May2027).IsSuccess.ShouldBeTrue();

        Planned(f.Water)[4..].ShouldAllBe(amount => amount == 800m);
    }

    [Test]
    public void ADatedChangeReplacesTheOneStoredInTheSameMonth()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(7, [new LineAmount(f.Water.Id, Rand(600))], May2027);
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 7, Rand(650));

        f.Budget.CommitProposal(f.Proposal.Id, May2027).IsSuccess.ShouldBeTrue();

        f.Water.Changes.Select(c => (c.Month, c.Amount.Amount)).ShouldBe([(1, 500m), (7, 650m)]);
    }

    [Test]
    public void AnEventAmountIsAppliedInItsMonth()
    {
        Fixture f = NewFixture();
        f.Budget.StageEventAmount(f.Proposal.Id, f.Service.Id, 9, Rand(2400), May2027);

        f.Budget.CommitProposal(f.Proposal.Id, May2027).IsSuccess.ShouldBeTrue();

        f.Service.EventAmounts.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            e => e.Month.ShouldBe(9),
            e => e.Amount.Amount.ShouldBe(2400m));
        Planned(f.Service)[8].ShouldBe(2400m);
    }

    [Test]
    public void AnEventAmountInAMonthFrozenSinceItWasStagedIsLeftOut()
    {
        Fixture f = NewFixture();
        f.Budget.StageEventAmount(f.Proposal.Id, f.Service.Id, 4, Rand(1500), March2027);
        f.Budget.StageEventAmount(f.Proposal.Id, f.Service.Id, 9, Rand(2400), March2027);

        f.Budget.CommitProposal(f.Proposal.Id, May2027).IsSuccess.ShouldBeTrue();

        f.Service.EventAmounts.Select(e => e.Month).ShouldBe([9]);
        Planned(f.Service)[3].ShouldBe(0m);
    }

    [Test]
    public void AConditionalChangeIsAddedBesideTheLinesOwnAndFollowsItsTrigger()
    {
        Fixture f = NewFixture();
        f.Budget.StageConditionalChange(f.Proposal.Id, f.Rates.Id, f.School.Id, 10m, null);

        f.Budget.CommitProposal(f.Proposal.Id, May2027).IsSuccess.ShouldBeTrue();

        f.Rates.ConditionalChanges.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            c => c.TriggerId.ShouldBe(f.School.Id),
            c => c.Percent.ShouldBe(10m),
            c => c.Amount.ShouldBeNull());
        Planned(f.Rates).ShouldBe([300m, 300m, 300m, 300m, 300m, 300m, 300m, 330m, 330m, 330m, 330m, 330m]);
    }

    [Test]
    public void ANewLineIsAddedToThePlanWithTheChangesStagedToIt()
    {
        Fixture f = NewFixture();
        Category car = f.Budget.AddCategory("Car", null).Value;
        ProposalChange staged = f.Budget.StageNewLine(f.Proposal.Id, NewLineIn(car, "Car insurance"), Members, Tags).Value;
        f.Budget.StageDatedChange(f.Proposal.Id, staged.NewLineId!.Value, 6, Rand(1200));
        f.Budget.StageConditionalChange(f.Proposal.Id, staged.NewLineId!.Value, f.School.Id, null, Rand(100));
        f.Budget.ClearDomainEvents();

        IReadOnlyList<CommittedLine> committed = f.Budget.CommitProposal(f.Proposal.Id, May2027).Value;

        Line added = f.Budget.Lines.Where(l => l.Name == "Car insurance").ShouldHaveSingleItem();
        ItShouldBeTheLineAsStaged();
        ItShouldPlanItsChanges();
        ItShouldMarkItsCategorySetUp();
        ItShouldRaiseTheLineAndTheCommit();

        void ItShouldBeTheLineAsStaged() => added.ShouldSatisfyAllConditions(
            l => l.CategoryId.ShouldBe(car.Id),
            l => l.Direction.ShouldBe(LineDirection.Expense),
            l => l.LineType.ShouldBe(LineType.Fixed),
            l => l.Payers.ShouldBe([new Payer(Wilma, 100)]),
            l => l.Beneficiary.ShouldBe(Beneficiary.Household),
            l => l.TakesPayments.ShouldBeTrue(),
            l => committed.ShouldHaveSingleItem().LineId.ShouldBe(l.Id));

        void ItShouldPlanItsChanges() =>
            Planned(added).ShouldBe([0m, 0m, 0m, 0m, 0m, 1200m, 1200m, 1300m, 1300m, 1300m, 1300m, 1300m]);

        void ItShouldMarkItsCategorySetUp() => car.IsSetUp.ShouldBeTrue();

        void ItShouldRaiseTheLineAndTheCommit()
        {
            f.Budget.DomainEvents.OfType<LineAddedEvent>().ShouldHaveSingleItem().LineId.ShouldBe(added.Id);
            f.Budget.DomainEvents.OfType<ProposalCommittedEvent>().ShouldHaveSingleItem().LineIds.ShouldBe([added.Id]);
        }
    }

    [Test]
    public void ACommitPlansWhatThePreviewShowed()
    {
        Fixture f = NewFixture();
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 3, Rand(900));
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 10, Rand(950));
        f.Budget.StageConditionalChange(f.Proposal.Id, f.Rates.Id, f.School.Id, null, Rand(50));
        f.Budget.StageEventAmount(f.Proposal.Id, f.Service.Id, 11, Rand(3100), May2027);
        ProposalChange garden = f.Budget.StageNewLine(f.Proposal.Id, NewLineIn(f.Home, "Garden service"), Members, Tags).Value;
        f.Budget.StageDatedChange(f.Proposal.Id, garden.NewLineId!.Value, 7, Rand(400));
        PlanPreview preview = f.Budget.Preview([f.Proposal.Id], May2027).Value;

        f.Budget.CommitProposal(f.Proposal.Id, May2027).IsSuccess.ShouldBeTrue();

        foreach (PreviewedLine previewed in preview.Lines)
        {
            Line line = previewed.IsNew
                ? f.Budget.Lines.Single(l => l.Name == previewed.Name)
                : f.Budget.Lines.Single(l => l.Id == previewed.Id);
            Planned(line).ShouldBe([.. previewed.Months.Select(m => m.Amount.Amount)], previewed.Name);
        }
    }

    [Test]
    public void OtherProposalsStayAsTheyAre()
    {
        Fixture f = NewFixture();
        Proposal other = f.Budget.CreateProposal("Solar panels").Value;
        f.Budget.StageDatedChange(other.Id, f.Water.Id, 6, Rand(400));
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(900));

        f.Budget.CommitProposal(f.Proposal.Id, May2027).IsSuccess.ShouldBeTrue();

        f.Budget.Proposals.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            p => p.Id.ShouldBe(other.Id),
            p => p.Changes.ShouldHaveSingleItem().Amount!.Value.Amount.ShouldBe(400m));
    }

    [Test]
    public void AnEmptyProposalIsDeletedAndThePlanStays()
    {
        Fixture f = NewFixture();

        IReadOnlyList<CommittedLine> committed = f.Budget.CommitProposal(f.Proposal.Id, May2027).Value;

        committed.ShouldBeEmpty();
        f.Budget.Proposals.ShouldBeEmpty();
        Planned(f.Water).ShouldAllBe(amount => amount == 500m);
    }

    [Test]
    public void AProposalForANextYearAppliesFromJanuary()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2028).Value;
        Category home = budget.AddCategory("Home", null).Value;
        Line water = AddLine(budget, home, "Water", LineType.Fixed);
        Proposal proposal = budget.CreateProposal("Next year").Value;
        budget.StageDatedChange(proposal.Id, water.Id, 1, Rand(700));

        budget.CommitProposal(proposal.Id, May2027).Value.ShouldHaveSingleItem().Months.Count.ShouldBe(12);

        Planned(water).ShouldAllBe(amount => amount == 700m);
    }

    // ---- helpers

    private static IReadOnlySet<UserId> Members { get; } = new HashSet<UserId> { Wilma };

    private static IReadOnlySet<BeneficiaryTagId> Tags { get; } = new HashSet<BeneficiaryTagId>();

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static void ItShouldChangeNothing(Fixture f)
    {
        f.Budget.Proposals.ShouldHaveSingleItem().Id.ShouldBe(f.Proposal.Id);
        f.Budget.DomainEvents.ShouldBeEmpty();
        Planned(f.Water).ShouldAllBe(amount => amount == 500m);
        f.Service.EventAmounts.ShouldBeEmpty();
    }

    private static decimal[] Planned(Line line)
    {
        decimal[] months = new decimal[12];
        foreach (PlannedAmount planned in line.PlannedAmounts)
        {
            months[planned.Month - 1] = planned.Amount.Amount;
        }

        return months;
    }

    private static NewLine NewLineIn(Category category, string name) => new(
        category.Id, name, LineDirection.Expense, LineType.Fixed, [new Payer(Wilma, 100)], Beneficiary.Household);

    private static Fixture NewFixture()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        Line water = AddLine(budget, home, "Water", LineType.Fixed);
        Line rates = AddLine(budget, home, "Rates", LineType.Fixed);
        Line service = AddLine(budget, home, "Car service", LineType.Event);
        budget.Commit(1, [new LineAmount(water.Id, Rand(500)), new LineAmount(rates.Id, Rand(300))], new DateOnly(2027, 1, 1));
        Trigger school = budget.AddTrigger("New school", 8, May2027).Value;
        Proposal proposal = budget.CreateProposal("Move to the new school").Value;
        budget.ClearDomainEvents();

        return new Fixture(budget, home, water, rates, service, school, proposal);
    }

    private static Line AddLine(BudgetAggregate budget, Category home, string name, LineType lineType)
    {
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
