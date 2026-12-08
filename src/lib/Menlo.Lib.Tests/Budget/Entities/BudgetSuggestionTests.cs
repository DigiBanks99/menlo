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
/// The agent's suggestions: the marker, trigger and reason on a proposal, one open suggestion for each line and
/// trigger, and what the budget remembers of the ones a member dropped.
/// </summary>
public sealed class BudgetSuggestionTests
{
    private static readonly UserId Wilma = UserId.NewId();

    [Test]
    public void ASuggestionIsAProposalMarkedWithItsTriggerLineAndReason()
    {
        (BudgetAggregate budget, Line water) = NewBudget();

        Result<SuggestionResult, BudgetError> result = budget.Suggest(
            water.Id, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse, "  Plan for what Water costs ", "  Paid R640 a month for 3 months against R500 planned. ");

        ItShouldBeMade();
        ItShouldBeAProposalMarkedAsTheAgents();
        ItShouldKeepTheReasonTrimmed();
        ItShouldAnnounceTheProposal();

        void ItShouldBeMade() => result.Value.Outcome.ShouldBe(SuggestionOutcome.Created);

        void ItShouldBeAProposalMarkedAsTheAgents() => budget.Proposals.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            p => p.IsSuggestion.ShouldBeTrue(),
            p => p.Name.ShouldBe("Plan for what Water costs"),
            p => p.Trigger.ShouldBe(SuggestionTrigger.VariableOverTrend),
            p => p.SuggestedLineId.ShouldBe(water.Id),
            p => p.Band.ShouldBe(VarianceBand.Worse),
            p => p.WorkedOn.ShouldBeFalse());

        void ItShouldKeepTheReasonTrimmed() =>
            result.Value.Proposal!.Reason.ShouldBe("Paid R640 a month for 3 months against R500 planned.");

        void ItShouldAnnounceTheProposal() =>
            budget.DomainEvents.OfType<ProposalCreatedEvent>().ShouldHaveSingleItem().ProposalId.ShouldBe(result.Value.Proposal!.Id);
    }

    [Test]
    public void AProposalAMemberMakesIsNotASuggestion()
    {
        (BudgetAggregate budget, _) = NewBudget();

        Proposal proposal = budget.CreateProposal("Holiday").Value;

        proposal.ShouldSatisfyAllConditions(
            p => p.IsSuggestion.ShouldBeFalse(),
            p => p.Trigger.ShouldBeNull(),
            p => p.Reason.ShouldBeNull(),
            p => p.SuggestedLineId.ShouldBeNull());
    }

    [Test]
    public void ALineHasOneOpenSuggestionForEachTrigger()
    {
        (BudgetAggregate budget, Line water) = NewBudget();

        Suggest(budget, water, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse);
        Suggest(budget, water, SuggestionTrigger.FixedAmountChanged, VarianceBand.Worse);
        SuggestionResult again = Suggest(budget, water, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse);

        again.Outcome.ShouldBe(SuggestionOutcome.Unchanged);
        budget.Proposals.Count.ShouldBe(2);
    }

    [Test]
    public void ASuggestionIsReplacedWhenTheFiguresMove()
    {
        (BudgetAggregate budget, Line water) = NewBudget();
        Proposal first = Suggest(budget, water, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse).Proposal!;
        first.ShouldNotBeNull();

        SuggestionResult result = budget.Suggest(
            water.Id, SuggestionTrigger.VariableOverTrend, VarianceBand.WellWorse, "Plan for what Water costs", "Paid R900 a month.").Value;

        result.Outcome.ShouldBe(SuggestionOutcome.Replaced);
        budget.Proposals.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            p => p.Id.ShouldBe(first.Id),
            p => p.Band.ShouldBe(VarianceBand.WellWorse),
            p => p.Reason.ShouldBe("Paid R900 a month."));
    }

    [Test]
    public void ASuggestionAMemberRenamedIsLeftAlone()
    {
        (BudgetAggregate budget, Line water) = NewBudget();
        Proposal suggestion = Suggest(budget, water, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse).Proposal!;
        budget.RenameProposal(suggestion.Id, "My own name");

        SuggestionResult result = budget.Suggest(
            water.Id, SuggestionTrigger.VariableOverTrend, VarianceBand.WellWorse, "Plan for what Water costs", "Paid R900 a month.").Value;

        result.Outcome.ShouldBe(SuggestionOutcome.LeftAlone);
        budget.Proposals.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            p => p.Name.ShouldBe("My own name"),
            p => p.Band.ShouldBe(VarianceBand.Worse),
            p => p.WorkedOn.ShouldBeTrue());
    }

    [Test]
    public void ASuggestionAMemberStagedAChangeIntoIsLeftAlone()
    {
        (BudgetAggregate budget, Line water) = NewBudget();
        Proposal suggestion = Suggest(budget, water, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse).Proposal!;
        budget.StageDatedChange(suggestion.Id, water.Id, 6, Rand(700)).IsSuccess.ShouldBeTrue();

        SuggestionResult result = Suggest(budget, water, SuggestionTrigger.VariableOverTrend, VarianceBand.WellWorse);

        result.Outcome.ShouldBe(SuggestionOutcome.LeftAlone);
        suggestion.Changes.Count.ShouldBe(1);
    }

    [Test]
    public void AProposalAMemberMadeIsNeverMarkedWorkedOn()
    {
        (BudgetAggregate budget, Line water) = NewBudget();
        Proposal proposal = budget.CreateProposal("Holiday").Value;

        budget.RenameProposal(proposal.Id, "Trip");
        budget.StageDatedChange(proposal.Id, water.Id, 6, Rand(700));

        proposal.WorkedOn.ShouldBeFalse();
    }

    [Test]
    public void DroppingASuggestionRemembersItAndItIsNotMadeAgain()
    {
        (BudgetAggregate budget, Line water) = NewBudget();
        Proposal suggestion = Suggest(budget, water, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse).Proposal!;

        budget.DropProposal(suggestion.Id).IsSuccess.ShouldBeTrue();
        SuggestionResult again = Suggest(budget, water, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse);

        budget.DroppedSuggestions.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            d => d.LineId.ShouldBe(water.Id),
            d => d.Trigger.ShouldBe(SuggestionTrigger.VariableOverTrend),
            d => d.Band.ShouldBe(VarianceBand.Worse));
        again.Outcome.ShouldBe(SuggestionOutcome.Remembered);
        again.Proposal.ShouldBeNull();
        budget.Proposals.ShouldBeEmpty();
    }

    [Test]
    public void ADroppedSuggestionIsNotMadeAgainWhileTheLineIsDoingBetter()
    {
        (BudgetAggregate budget, Line water) = NewBudget();
        Proposal suggestion = Suggest(budget, water, SuggestionTrigger.VariableOverTrend, VarianceBand.WellWorse).Proposal!;
        budget.DropProposal(suggestion.Id);

        SuggestionResult result = Suggest(budget, water, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse);

        result.Outcome.ShouldBe(SuggestionOutcome.Remembered);
    }

    [Test]
    public void ADroppedSuggestionLapsesWhenTheLineIsDoingWorse()
    {
        (BudgetAggregate budget, Line water) = NewBudget();
        Proposal suggestion = Suggest(budget, water, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse).Proposal!;
        budget.DropProposal(suggestion.Id);

        SuggestionResult result = Suggest(budget, water, SuggestionTrigger.VariableOverTrend, VarianceBand.WellWorse);

        result.Outcome.ShouldBe(SuggestionOutcome.Created);
        budget.Proposals.ShouldHaveSingleItem().Band.ShouldBe(VarianceBand.WellWorse);
    }

    [Test]
    public void DroppingAgainUpdatesHowTheLineWasDoing()
    {
        (BudgetAggregate budget, Line water) = NewBudget();
        budget.DropProposal(Suggest(budget, water, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse).Proposal!.Id);
        budget.DropProposal(Suggest(budget, water, SuggestionTrigger.VariableOverTrend, VarianceBand.WellWorse).Proposal!.Id);

        budget.DroppedSuggestions.ShouldHaveSingleItem().Band.ShouldBe(VarianceBand.WellWorse);
        Suggest(budget, water, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse).Outcome.ShouldBe(SuggestionOutcome.Remembered);
    }

    [Test]
    [Arguments("NotKnown", "Better")]
    [Arguments("OnPlan", "Better")]
    [Arguments("NotKnown", "OnPlan")]
    [Arguments("OnPlan", "NotKnown")]
    [Arguments("Better", "OnPlan")]
    [Arguments("Worse", "Worse")]
    [Arguments("WellWorse", "Worse")]
    public void ADroppedSuggestionStaysAwayWhenTheLineIsNotMoreSevere(string droppedAt, string now)
    {
        (BudgetAggregate budget, Line water) = NewBudget();
        budget.DropProposal(Suggest(budget, water, SuggestionTrigger.VariableOverTrend, VarianceBand.Parse(droppedAt)).Proposal!.Id);

        SuggestionResult result = Suggest(budget, water, SuggestionTrigger.VariableOverTrend, VarianceBand.Parse(now));

        result.Outcome.ShouldBe(SuggestionOutcome.Remembered);
    }

    [Test]
    [Arguments("NotKnown", "Worse")]
    [Arguments("OnPlan", "WellWorse")]
    [Arguments("Better", "Worse")]
    [Arguments("Worse", "WellWorse")]
    public void ADroppedSuggestionComesBackWhenTheLineIsMoreSevere(string droppedAt, string now)
    {
        (BudgetAggregate budget, Line water) = NewBudget();
        budget.DropProposal(Suggest(budget, water, SuggestionTrigger.VariableOverTrend, VarianceBand.Parse(droppedAt)).Proposal!.Id);

        SuggestionResult result = Suggest(budget, water, SuggestionTrigger.VariableOverTrend, VarianceBand.Parse(now));

        result.Outcome.ShouldBe(SuggestionOutcome.Created);
    }

    [Test]
    public void ADroppedNetSuggestionRemembersTheNetAndItsLowestFigure()
    {
        (BudgetAggregate budget, Line water) = NewBudget();
        budget.DropProposal(SuggestForNet(budget, water, VarianceBand.OnPlan, Wilma, -500m).Proposal!.Id);

        DroppedSuggestion dropped = budget.DroppedSuggestions.ShouldHaveSingleItem();
        dropped.NetMemberId.ShouldBe(Wilma);
        dropped.NetLowestPlanned!.Value.Amount.ShouldBe(-500m);
    }

    [Test]
    public void ADroppedNetSuggestionComesBackWhenTheNetIsLower()
    {
        (BudgetAggregate budget, Line water) = NewBudget();
        budget.DropProposal(SuggestForNet(budget, water, VarianceBand.OnPlan, Wilma, -500m).Proposal!.Id);

        SuggestionResult result = SuggestForNet(budget, water, VarianceBand.OnPlan, Wilma, -800m);

        result.Outcome.ShouldBe(SuggestionOutcome.Created);
        result.Proposal!.NetLowestPlanned!.Value.Amount.ShouldBe(-800m);
    }

    [Test]
    [Arguments(-500)]
    [Arguments(-200)]
    [Arguments(100)]
    public void ADroppedNetSuggestionStaysAwayWhenTheNetIsTheSameOrBetter(int lowest)
    {
        (BudgetAggregate budget, Line water) = NewBudget();
        budget.DropProposal(SuggestForNet(budget, water, VarianceBand.OnPlan, Wilma, -500m).Proposal!.Id);

        SuggestionResult result = SuggestForNet(budget, water, VarianceBand.OnPlan, Wilma, lowest);

        result.Outcome.ShouldBe(SuggestionOutcome.Remembered);
    }

    [Test]
    public void ADroppedNetSuggestionComesBackWhenTheLineIsMoreSevereEvenIfTheNetIsBetter()
    {
        (BudgetAggregate budget, Line water) = NewBudget();
        budget.DropProposal(SuggestForNet(budget, water, VarianceBand.OnPlan, null, -500m).Proposal!.Id);

        SuggestForNet(budget, water, VarianceBand.Worse, null, -100m).Outcome.ShouldBe(SuggestionOutcome.Created);
    }

    [Test]
    public void ADroppedNetSuggestionIgnoresAnotherNetsFigure()
    {
        (BudgetAggregate budget, Line water) = NewBudget();
        budget.DropProposal(SuggestForNet(budget, water, VarianceBand.OnPlan, Wilma, -500m).Proposal!.Id);

        SuggestForNet(budget, water, VarianceBand.OnPlan, null, -900m).Outcome.ShouldBe(SuggestionOutcome.Remembered);
    }

    [Test]
    public void ADroppedSuggestionWithNoNetKeepsBandOnlyBehaviour()
    {
        (BudgetAggregate budget, Line water) = NewBudget();
        budget.DropProposal(Suggest(budget, water, SuggestionTrigger.NetCut, VarianceBand.OnPlan).Proposal!.Id);

        budget.DroppedSuggestions.ShouldHaveSingleItem().Net.ShouldBeNull();
        SuggestForNet(budget, water, VarianceBand.OnPlan, Wilma, -900m).Outcome.ShouldBe(SuggestionOutcome.Remembered);
    }

    [Test]
    public void DropMemoryIsForOneLineAndTrigger()
    {
        (BudgetAggregate budget, Line water) = NewBudget();
        Line rates = AddLine(budget, "Rates");
        budget.DropProposal(Suggest(budget, water, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse).Proposal!.Id);

        SuggestionResult otherTrigger = Suggest(budget, water, SuggestionTrigger.FixedAmountChanged, VarianceBand.Worse);
        SuggestionResult otherLine = Suggest(budget, rates, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse);

        otherTrigger.Outcome.ShouldBe(SuggestionOutcome.Created);
        otherLine.Outcome.ShouldBe(SuggestionOutcome.Created);
    }

    [Test]
    public void DroppingAProposalAMemberMadeRemembersNothing()
    {
        (BudgetAggregate budget, _) = NewBudget();
        Proposal proposal = budget.CreateProposal("Holiday").Value;

        budget.DropProposal(proposal.Id);

        budget.DroppedSuggestions.ShouldBeEmpty();
    }

    [Test]
    public void CommittingASuggestionRemembersNothing()
    {
        (BudgetAggregate budget, Line water) = NewBudget();
        Proposal suggestion = Suggest(budget, water, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse).Proposal!;
        budget.StageDatedChange(suggestion.Id, water.Id, 6, Rand(700));

        budget.CommitProposal(suggestion.Id, new DateOnly(2027, 5, 1)).IsSuccess.ShouldBeTrue();

        budget.DroppedSuggestions.ShouldBeEmpty();
        Suggest(budget, water, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse).Outcome.ShouldBe(SuggestionOutcome.Created);
    }

    [Test]
    public void RemovingALineTakesItsSuggestionsAndMemoryWithIt()
    {
        (BudgetAggregate budget, Line water) = NewBudget();
        Line rates = AddLine(budget, "Rates");
        budget.DropProposal(Suggest(budget, water, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse).Proposal!.Id);
        Suggest(budget, water, SuggestionTrigger.FixedAmountChanged, VarianceBand.Worse);
        Suggest(budget, rates, SuggestionTrigger.FixedAmountChanged, VarianceBand.Worse);

        budget.RemoveLine(water.Id, hasPayments: false, hasFrozenPlannedAmount: false).IsSuccess.ShouldBeTrue();

        budget.DroppedSuggestions.ShouldBeEmpty();
        budget.Proposals.ShouldHaveSingleItem().SuggestedLineId.ShouldBe(rates.Id);
    }

    [Test]
    public void YearCopyLeavesTheAgentsSuggestionsBehind()
    {
        (BudgetAggregate budget, Line water) = NewBudget();
        Suggest(budget, water, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse);
        budget.CreateProposal("Holiday");

        BudgetAggregate next = budget.CopyToNextYear().Value;

        next.Proposals.ShouldHaveSingleItem().Name.ShouldBe("Holiday");
        next.DroppedSuggestions.ShouldBeEmpty();
    }

    [Test]
    public void ALineTheAgentNeverChangesCantBeSuggestedFor()
    {
        (BudgetAggregate budget, _) = NewBudget();
        Line pay = AddLine(budget, "Salary", LineDirection.Income);

        Result<SuggestionResult, BudgetError> result = budget.Suggest(
            pay.Id, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse, "Name", "Reason");

        result.Error.ShouldBeOfType<SuggestionNotAllowedError>().LineId.ShouldBe(pay.Id);
        budget.Proposals.ShouldBeEmpty();
    }

    [Test]
    public void ALineTheBudgetDoesNotHaveCantBeSuggestedFor()
    {
        (BudgetAggregate budget, _) = NewBudget();

        Result<SuggestionResult, BudgetError> result = budget.Suggest(
            LineId.NewId(), SuggestionTrigger.EventMissed, VarianceBand.Worse, "Name", "Reason");

        result.Error.ShouldBeOfType<LineNotFoundError>();
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("   ")]
    public void ASuggestionNeedsAName(string? name)
    {
        (BudgetAggregate budget, Line water) = NewBudget();

        Result<SuggestionResult, BudgetError> result = budget.Suggest(
            water.Id, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse, name, "Reason");

        result.Error.ShouldBeOfType<InvalidProposalNameError>();
        budget.Proposals.ShouldBeEmpty();
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("   ")]
    public void ASuggestionNeedsAReason(string? reason)
    {
        (BudgetAggregate budget, Line water) = NewBudget();

        Result<SuggestionResult, BudgetError> result = budget.Suggest(
            water.Id, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse, "Name", reason);

        result.Error.ShouldBeOfType<InvalidSuggestionReasonError>();
        budget.Proposals.ShouldBeEmpty();
    }

    [Test]
    public void AReasonCanBeAtTheLimitButNotOverIt()
    {
        (BudgetAggregate budget, Line water) = NewBudget();

        Result<SuggestionResult, BudgetError> atLimit = budget.Suggest(
            water.Id, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse, "Name", new string('a', Proposal.MaxReasonLength));
        Result<SuggestionResult, BudgetError> over = budget.Suggest(
            water.Id, SuggestionTrigger.FixedAmountChanged, VarianceBand.Worse, "Name", new string('a', Proposal.MaxReasonLength + 1));

        atLimit.IsSuccess.ShouldBeTrue();
        over.Error.ShouldBeOfType<InvalidSuggestionReasonError>();
    }

    // ---- helpers

    private static IReadOnlySet<UserId> Members { get; } = new HashSet<UserId> { Wilma };

    private static IReadOnlySet<BeneficiaryTagId> Tags { get; } = new HashSet<BeneficiaryTagId>();

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static SuggestionResult Suggest(BudgetAggregate budget, Line line, SuggestionTrigger trigger, VarianceBand band) =>
        budget.Suggest(line.Id, trigger, band, $"Plan for what {line.Name} costs", $"{line.Name} is {band}.").Value;

    private static SuggestionResult SuggestForNet(BudgetAggregate budget, Line line, VarianceBand band, UserId? member, decimal lowest) =>
        budget.Suggest(
            line.Id,
            SuggestionTrigger.NetCut,
            band,
            $"Cut {line.Name}",
            "A net goes below zero.",
            new NetFigure(member, Rand(lowest))).Value;

    private static (BudgetAggregate Budget, Line Water) NewBudget()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Line water = AddLine(budget, "Water");
        budget.Commit(1, [new LineAmount(water.Id, Rand(500))], new DateOnly(2027, 1, 1));
        budget.ClearDomainEvents();
        return (budget, water);
    }

    private static Line AddLine(BudgetAggregate budget, string name, LineDirection direction = LineDirection.Expense)
    {
        Category home = budget.Categories.FirstOrDefault(c => c.Name == "Home") ?? budget.AddCategory("Home", null).Value;
        Line line = budget.AddLine(
            new NewLine(home.Id, name, direction, LineType.Variable, [new Payer(Wilma, 100)], Beneficiary.Household),
            Members,
            Tags).Value;
        budget.ClearDomainEvents();
        return line;
    }
}
