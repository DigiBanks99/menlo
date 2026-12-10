using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget;

/// <summary>
/// Writing the check's accepted candidates as suggestions: each holds everything the candidate changes, a line has one
/// open suggestion for each kind of candidate, and the agent's own is replaced when the figures move.
/// </summary>
public sealed class CandidateSuggestionTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly UserId Anna = UserId.NewId();
    private static readonly DateOnly January = new(2027, 1, 1);
    private static readonly DateOnly June = new(2027, 6, 1);
    private static readonly HashSet<UserId> Members = [Wilma, Anna];

    [Test]
    public void ACutBecomesASuggestionWithItsReasonAndItsChange()
    {
        Home home = SetUp();
        CheckedCandidate cut = home.Check().Cut(home.Food.Id, 6, Rand(5000), "Food has room.").Value;

        SuggestionResult result = home.Budget.SuggestCandidate(cut, June).Value;

        result.Outcome.ShouldBe(SuggestionOutcome.Created);
        Proposal suggestion = result.Proposal!;
        suggestion.IsSuggestion.ShouldBeTrue();
        suggestion.Trigger.ShouldBe(SuggestionTrigger.NetCut);
        suggestion.SuggestedLineId.ShouldBe(home.Food.Id);
        suggestion.Name.ShouldBe("Cut Food to R5 000 from June");
        suggestion.Reason.ShouldBe("Food has room.");
        suggestion.WorkedOn.ShouldBeFalse();
        ProposalChange change = suggestion.Changes.ShouldHaveSingleItem();
        change.Month.ShouldBe(6);
        change.Amount!.Value.Amount.ShouldBe(5000m);
    }

    [Test]
    public void APauseCarriesBothOfItsDatedChanges()
    {
        Home home = SetUp();
        CheckedCandidate pause = home.Check().Pause(home.Subscriptions.Id, 6, 9, "Skip the summer.").Value;

        Proposal suggestion = home.Budget.SuggestCandidate(pause, June).Value.Proposal!;

        suggestion.Trigger.ShouldBe(SuggestionTrigger.NetPause);
        suggestion.Name.ShouldBe("Pause Subscriptions from June until September");
        suggestion.Changes.Select(c => (c.Month, c.Amount!.Value.Amount)).ShouldBe([(6, 0m), (9, 1500m)]);
    }

    [Test]
    public void AWhoPaysChangeCarriesItsPayersFromItsMonth()
    {
        Home home = SetUp();
        CheckedCandidate shared = home.Check().ChangePayers(home.Food.Id, 7, [new Payer(Wilma, 50), new Payer(Anna, 50)], "Share the food.").Value;

        Proposal suggestion = home.Budget.SuggestCandidate(shared, June).Value.Proposal!;

        suggestion.Trigger.ShouldBe(SuggestionTrigger.NetWhoPays);
        ProposalChange change = suggestion.Changes.ShouldHaveSingleItem();
        change.Kind.ShouldBe(ProposalChangeKind.PayersChange);
        change.Month.ShouldBe(7);
        change.Payers.Select(p => (p.UserId, p.Percent)).ShouldBe([(Wilma, 50), (Anna, 50)], ignoreOrder: true);
        home.Budget.Lines.Single(l => l.Id == home.Food.Id).PayersFor(7, new Dictionary<TriggerId, int>()).Single().UserId.ShouldBe(Wilma);
    }

    [Test]
    public void MovingMoneyIsASuggestionOfItsOwnKind()
    {
        Home home = SetUp();
        CheckedCandidate moved = home.Check().MoveMoney(home.Food.Id, 6, Wilma, Anna, 20, "Anna takes some.").Value;

        Proposal suggestion = home.Budget.SuggestCandidate(moved, June).Value.Proposal!;

        suggestion.Trigger.ShouldBe(SuggestionTrigger.NetMoveMoney);
        suggestion.Changes.ShouldHaveSingleItem().Payers.Single(p => p.UserId == Anna).Percent.ShouldBe(20);
    }

    [Test]
    public void SeveralCandidatesAreSeveralSuggestionsAndTheyAreChecked()
    {
        Home home = SetUp();
        ProposalCheck check = home.Check();
        CheckedCandidate cut = check.Cut(home.Food.Id, 6, Rand(5500), "Food has room.").Value;
        CheckedCandidate pause = check.Pause(home.Subscriptions.Id, 6, 8, "Skip.").Value;

        home.Budget.SuggestCandidate(cut, June).Value.Outcome.ShouldBe(SuggestionOutcome.Created);
        home.Budget.SuggestCandidate(pause, June).Value.Outcome.ShouldBe(SuggestionOutcome.Created);

        home.Budget.Proposals.Count(p => p.IsSuggestion).ShouldBe(2);
        home.Budget.Preview(home.Budget.Proposals.Select(p => p.Id), June).Value.Proposals.ShouldAllBe(p => p.Conflict == null);
    }

    [Test]
    public void TheSameCandidateAgainChangesNothingAndMovedFiguresReplaceTheSuggestion()
    {
        Home home = SetUp();
        Proposal first = home.Budget.SuggestCandidate(home.Check().Cut(home.Food.Id, 6, Rand(5000), "Food has room.").Value, June).Value.Proposal!;

        SuggestionResult same = home.Budget.SuggestCandidate(home.Check().Cut(home.Food.Id, 6, Rand(5000), "Food has room.").Value, June).Value;
        SuggestionResult moved = home.Budget.SuggestCandidate(home.Check().Cut(home.Food.Id, 6, Rand(4500), "Food has more room.").Value, June).Value;

        same.Outcome.ShouldBe(SuggestionOutcome.Unchanged);
        moved.Outcome.ShouldBe(SuggestionOutcome.Replaced);
        moved.Proposal.ShouldBeSameAs(first);
        first.Name.ShouldBe("Cut Food to R4 500 from June");
        first.Changes.ShouldHaveSingleItem().Amount!.Value.Amount.ShouldBe(4500m);
        home.Budget.Proposals.Count(p => p.IsSuggestion).ShouldBe(1);
    }

    [Test]
    public void ASuggestionAMemberWorkedOnIsLeftAlone()
    {
        Home home = SetUp();
        Proposal first = home.Budget.SuggestCandidate(home.Check().Cut(home.Food.Id, 6, Rand(5000), "Food has room.").Value, June).Value.Proposal!;
        home.Budget.RenameProposal(first.Id, "My own name");

        SuggestionResult result = home.Budget.SuggestCandidate(home.Check().Cut(home.Food.Id, 6, Rand(4500), "More.").Value, June).Value;

        result.Outcome.ShouldBe(SuggestionOutcome.LeftAlone);
        first.Name.ShouldBe("My own name");
        first.Changes.Single().Amount!.Value.Amount.ShouldBe(5000m);
    }

    [Test]
    public void ADismissedSuggestionIsNotMadeAgainWhileTheLineIsNotDoingWorse()
    {
        Home home = SetUp();
        Proposal first = home.Budget.SuggestCandidate(home.Check().Cut(home.Food.Id, 6, Rand(5000), "Food has room.").Value, June).Value.Proposal!;
        home.Budget.DismissProposal(first.Id);

        SuggestionResult again = home.Budget.SuggestCandidate(home.Check().Cut(home.Food.Id, 6, Rand(5000), "Food has room.").Value, June).Value;

        again.Outcome.ShouldBe(SuggestionOutcome.Remembered);
        home.Budget.DismissedSuggestions.ShouldHaveSingleItem().Trigger.ShouldBe(SuggestionTrigger.NetCut);
        home.Budget.Proposals.ShouldBeEmpty();
    }

    [Test]
    public void ADismissedCandidateRemembersItsNetAndComesBackOnlyWhenThatNetIsLower()
    {
        Home home = SetUp();
        home.Budget.DismissProposal(home.Budget.SuggestCandidate(home.Check().Cut(home.Food.Id, 6, Rand(5500), "Food has room.").Value, June).Value.Proposal!.Id);

        DismissedSuggestion dismissed = home.Budget.DismissedSuggestions.ShouldHaveSingleItem();
        dismissed.NetMemberId.ShouldBe(Wilma);
        dismissed.NetLowestPlanned!.Value.Amount.ShouldBe(-500m);

        // Subscriptions plan R500 less, so Wilma's net is better after the same cut
        home.Budget.Commit(1, [new LineAmount(home.Subscriptions.Id, Rand(1000))], January);
        home.Budget.SuggestCandidate(home.Check().Cut(home.Food.Id, 6, Rand(5500), "Food has room.").Value, June).Value
            .Outcome.ShouldBe(SuggestionOutcome.Remembered);

        // Subscriptions plan R1 000 more than at first, so Wilma's net is lower after the same cut
        home.Budget.Commit(1, [new LineAmount(home.Subscriptions.Id, Rand(2500))], January);
        SuggestionResult worse = home.Budget.SuggestCandidate(home.Check().Cut(home.Food.Id, 6, Rand(5500), "Food has room.").Value, June).Value;

        worse.Outcome.ShouldBe(SuggestionOutcome.Created);
        worse.Proposal!.NetLowestPlanned!.Value.Amount.ShouldBe(-1500m);
    }

    [Test]
    public void ALineHasOneOpenSuggestionForEachKindOfCandidate()
    {
        Home home = SetUp();
        ProposalCheck check = home.Check();

        home.Budget.SuggestCandidate(check.Cut(home.Food.Id, 6, Rand(5500), "Cut.").Value, June);
        home.Budget.SuggestCandidate(check.ChangePayers(home.Food.Id, 8, [new Payer(Wilma, 50), new Payer(Anna, 50)], "Share.").Value, June);

        home.Budget.Proposals.Select(p => p.Trigger).ShouldBe([SuggestionTrigger.NetCut, SuggestionTrigger.NetWhoPays], ignoreOrder: true);
    }

    [Test]
    public void ACandidateForALineThatHasGoneIsRefused()
    {
        Home home = SetUp();
        CheckedCandidate cut = home.Check().Cut(home.Food.Id, 6, Rand(5000), "Food has room.").Value;
        home.Budget.RemoveLine(home.Food.Id, false, false);

        home.Budget.SuggestCandidate(cut, June).Error.ShouldBeOfType<LineNotFoundError>();
    }

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static Home SetUp()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category household = budget.AddCategory("Household", null).Value;
        Category pay = budget.AddCategory("Pay", null).Value;

        Line Add(Category category, string name, LineDirection direction, LineType type, bool canBeCut) => budget.AddLine(
            new NewLine(category.Id, name, direction, type, [new Payer(Wilma, 100)], Beneficiary.Household, canBeCut),
            Members,
            new HashSet<BeneficiaryTagId>(),
            new HashSet<RentalUnitId>()).Value;

        Line salary = Add(pay, "Salary", LineDirection.Income, LineType.Fixed, false);
        Line food = Add(household, "Food", LineDirection.Expense, LineType.Variable, true);
        Line subscriptions = Add(household, "Subscriptions", LineDirection.Expense, LineType.Fixed, true);
        Line insurance = Add(household, "Insurance", LineDirection.Expense, LineType.Fixed, false);

        budget.Commit(
            1,
            [
                new LineAmount(salary.Id, Rand(10_000)),
                new LineAmount(food.Id, Rand(6000)),
                new LineAmount(subscriptions.Id, Rand(1500)),
                new LineAmount(insurance.Id, Rand(3500))
            ],
            January);

        return new Home(budget, food, subscriptions);
    }

    private sealed record Home(BudgetAggregate Budget, Line Food, Line Subscriptions)
    {
        public IReadOnlyDictionary<UserId, string> Names { get; } = new Dictionary<UserId, string> { [Wilma] = "Wilma", [Anna] = "Anna" };

        public ProposalCheck Check() => new(Budget, June, MemberActuals.None, Names);
    }
}
