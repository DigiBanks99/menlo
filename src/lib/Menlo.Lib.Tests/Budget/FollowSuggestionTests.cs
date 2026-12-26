using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget;

/// <summary>
/// Follow suggestions: a dated change from the current month to the level a line is actually paid at, checked through
/// the preview, one for each line and trigger.
/// </summary>
public sealed class FollowSuggestionTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly DateOnly January = new(2027, 1, 1);
    private static readonly DateOnly June = new(2027, 6, 1);

    [Test]
    public void AVariableLineFollowsTheAverageOfItsLastThreeRecordedMonths()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From([Spend(2, home.Food, 9000), Spend(3, home.Food, 3000), Spend(4, home.Food, 3100), Spend(5, home.Food, 3200)]);

        Proposal suggestion = Follow(home, actuals, SuggestionTrigger.VariableOverTrend).Proposal!;

        suggestion.Name.ShouldBe("Follow Food at R3 100");
        suggestion.Reason!.ShouldContain("Following it plans R3 100 a month from June, in place of R2 500.");
        ProposalChange change = suggestion.Changes.ShouldHaveSingleItem();
        change.Kind.ShouldBe(ProposalChangeKind.DatedChange);
        change.LineId.ShouldBe(home.Food.Id);
        change.Month.ShouldBe(6);
        change.Amount!.Value.Amount.ShouldBe(3100m);
    }

    [Test]
    public void AFixedLineFollowsWhatItWasLastPaid()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From([Spend(4, home.Rates, 1200), Spend(5, home.Rates, 1210)]);

        Proposal suggestion = Follow(home, actuals, SuggestionTrigger.FixedAmountChanged).Proposal!;

        suggestion.Changes.ShouldHaveSingleItem().Amount!.Value.Amount.ShouldBe(1210m);
    }

    [Test]
    public void AProvisionFollowsItsRecentLevel()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From([Spend(1, home.Insurance, 2000), Spend(2, home.Insurance, 2000), Spend(3, home.Insurance, 2000)]);

        Proposal suggestion = Follow(home, actuals, SuggestionTrigger.ProvisionOver).Proposal!;

        suggestion.Changes.ShouldHaveSingleItem().Amount!.Value.Amount.ShouldBe(2000m);
    }

    [Test]
    public void TheSuggestionPlansTheLevelInThePreviewAndTheStoredPlanStays()
    {
        Home home = SetUp();
        Proposal suggestion = Follow(home, FoodActuals(home), SuggestionTrigger.VariableOverTrend).Proposal!;

        PreviewedMonth june = home.Budget.Preview([suggestion.Id], June).Value.Lines
            .Single(l => l.Id == home.Food.Id).Months.Single(m => m.Month == 6);

        june.Amount.Amount.ShouldBe(3100m);
        home.Budget.Lines.Single(l => l.Id == home.Food.Id).PlannedAmounts.Single(p => p.Month == 6).Amount.Amount.ShouldBe(2500m);
    }

    [Test]
    public void AnEventLinesMissedMonthHasNothingToFollow()
    {
        Home home = SetUp();

        SuggestionResult result = Follow(home, Actuals.None, SuggestionTrigger.EventMissed, home.Trip);

        result.Outcome.ShouldBe(SuggestionOutcome.NothingToFollow);
        home.Budget.Proposals.ShouldBeEmpty();
    }

    [Test]
    public void ALineThatAlreadyPlansItsLevelHasNothingToFollow()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From([Spend(3, home.Food, 2500), Spend(4, home.Food, 2500), Spend(5, home.Food, 2500)]);

        Follow(home, actuals, SuggestionTrigger.VariableOverTrend).Outcome.ShouldBe(SuggestionOutcome.NothingToFollow);
        home.Budget.Proposals.ShouldBeEmpty();
    }

    [Test]
    public void APastYearHasNoOpenMonthToFollowIn()
    {
        Home home = SetUp();

        SuggestionResult result = home.Budget.Follow(Finding(home.Food, SuggestionTrigger.VariableOverTrend), FoodActuals(home), new DateOnly(2028, 2, 1)).Value;

        result.Outcome.ShouldBe(SuggestionOutcome.NothingToFollow);
    }

    [Test]
    public void FollowingAgainWithTheSameFiguresChangesNothing()
    {
        Home home = SetUp();
        Proposal first = Follow(home, FoodActuals(home), SuggestionTrigger.VariableOverTrend).Proposal!;

        SuggestionResult again = Follow(home, FoodActuals(home), SuggestionTrigger.VariableOverTrend);

        again.Outcome.ShouldBe(SuggestionOutcome.Unchanged);
        again.Proposal.ShouldBeSameAs(first);
        first.Changes.Count.ShouldBe(1);
    }

    [Test]
    public void AMovedLevelReplacesTheAgentsOwnSuggestionAndItsChange()
    {
        Home home = SetUp();
        Proposal first = Follow(home, FoodActuals(home), SuggestionTrigger.VariableOverTrend).Proposal!;
        Actuals moved = Actuals.From([Spend(3, home.Food, 3400), Spend(4, home.Food, 3400), Spend(5, home.Food, 3400)]);

        SuggestionResult replaced = Follow(home, moved, SuggestionTrigger.VariableOverTrend);

        replaced.Outcome.ShouldBe(SuggestionOutcome.Replaced);
        replaced.Proposal.ShouldBeSameAs(first);
        first.Changes.ShouldHaveSingleItem().Amount!.Value.Amount.ShouldBe(3400m);
        home.Budget.Proposals.Count.ShouldBe(1);
    }

    [Test]
    public void ASuggestionAMemberHasWorkedOnIsLeftAlone()
    {
        Home home = SetUp();
        Proposal first = Follow(home, FoodActuals(home), SuggestionTrigger.VariableOverTrend).Proposal!;
        home.Budget.RenameProposal(first.Id, "Food, my way");
        Actuals moved = Actuals.From([Spend(3, home.Food, 3400), Spend(4, home.Food, 3400), Spend(5, home.Food, 3400)]);

        SuggestionResult result = Follow(home, moved, SuggestionTrigger.VariableOverTrend);

        result.Outcome.ShouldBe(SuggestionOutcome.LeftAlone);
        first.Name.ShouldBe("Food, my way");
        first.Changes.ShouldHaveSingleItem().Amount!.Value.Amount.ShouldBe(3100m);
    }

    [Test]
    public void EditingASuggestionsChangeMarksItAsWorkedOnUnlessTheEditIsRefused()
    {
        Home home = SetUp();
        Proposal suggestion = Follow(home, FoodActuals(home), SuggestionTrigger.VariableOverTrend).Proposal!;

        Edit(Rand(-1)).ShouldBeFalse();
        suggestion.WorkedOn.ShouldBeFalse();

        Edit(Rand(3000)).ShouldBeTrue();
        suggestion.WorkedOn.ShouldBeTrue();
        Follow(home, FoodActuals(home), SuggestionTrigger.VariableOverTrend).Outcome.ShouldBe(SuggestionOutcome.LeftAlone);

        bool Edit(Money amount) => home.Budget.EditProposalChange(
            suggestion.Id,
            suggestion.Changes.Single().Id,
            new ProposalChangeEdit(Amount: amount),
            June,
            new HashSet<UserId>(),
            new HashSet<BeneficiaryTagId>(),
            new HashSet<RentalUnitId>()).IsSuccess;
    }

    [Test]
    public void AMemberDismissingTheFollowIsRememberedUntilTheLineIsDoingWorse()
    {
        Home home = SetUp();
        Proposal first = Follow(home, FoodActuals(home), SuggestionTrigger.VariableOverTrend).Proposal!;
        home.Budget.DismissProposal(first.Id);

        Follow(home, FoodActuals(home), SuggestionTrigger.VariableOverTrend).Outcome.ShouldBe(SuggestionOutcome.Remembered);
        home.Budget.Proposals.ShouldBeEmpty();
    }

    [Test]
    public void AnIncomeLineIsNeverFollowed()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From([Spend(1, home.Salary, 20000), Spend(2, home.Salary, 20000), Spend(3, home.Salary, 20000)]);

        home.Budget.Follow(Finding(home.Salary, SuggestionTrigger.FixedAmountChanged), actuals, June).IsFailure.ShouldBeTrue();
        home.Budget.Proposals.ShouldBeEmpty();
    }

    [Test]
    public void AFindingOnALineTheBudgetDoesNotHaveIsRefused()
    {
        Home home = SetUp();
        Finding stray = new(LineId.NewId(), "Gone", LineDirection.Expense, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse, "Gone is off plan.");

        home.Budget.Follow(stray, FoodActuals(home), June).Error.ShouldBeOfType<LineNotFoundError>();
        home.Budget.Proposals.ShouldBeEmpty();
    }

    [Test]
    public void ALineWithNothingRecordedHasNothingToFollow()
    {
        Home home = SetUp();

        Follow(home, Actuals.None, SuggestionTrigger.VariableOverTrend).Outcome.ShouldBe(SuggestionOutcome.NothingToFollow);
        home.Budget.Proposals.ShouldBeEmpty();
    }

    [Test]
    public void AMonthRecordedAfterTheCurrentMonthIsNotTheLevel()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From([Spend(6, home.Food, 9000), Spend(7, home.Food, 9000)]);

        Follow(home, actuals, SuggestionTrigger.VariableOverTrend).Outcome.ShouldBe(SuggestionOutcome.NothingToFollow);
    }

    [Test]
    public void AnEventLineHasNothingToFollowWhateverTheTrigger()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From([Spend(3, home.Trip, 5000)]);

        Follow(home, actuals, SuggestionTrigger.VariableOverTrend, home.Trip).Outcome.ShouldBe(SuggestionOutcome.NothingToFollow);
        home.Budget.Proposals.ShouldBeEmpty();
    }

    [Test]
    public void AMonthThatNetsBelowZeroAfterRefundsHasNothingToFollow()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From([Spend(3, home.Food, -500), Spend(4, home.Food, -500), Spend(5, home.Food, -500)]);

        Follow(home, actuals, SuggestionTrigger.VariableOverTrend).Outcome.ShouldBe(SuggestionOutcome.NothingToFollow);
        home.Budget.Proposals.ShouldBeEmpty();
    }

    [Test]
    public void ALineThatWasPaidNothingFollowsToZero()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From([Spend(3, home.Food, 0), Spend(4, home.Food, 0), Spend(5, home.Food, 0)]);

        Proposal suggestion = Follow(home, actuals, SuggestionTrigger.VariableUnderTrend).Proposal!;

        suggestion.Changes.ShouldHaveSingleItem().Amount!.Value.Amount.ShouldBe(0m);
    }

    [Test]
    public void ASuggestionThePreviewDoesNotShowTakingEffectIsNotKept()
    {
        Home home = SetUp();

        // An override in the month wins over any change to the baseline, so the follow would plan nothing new
        home.Budget.Override(home.Food.Id, 6, Rand(2000), June);

        SuggestionResult result = Follow(home, FoodActuals(home), SuggestionTrigger.VariableOverTrend);

        result.Outcome.ShouldBe(SuggestionOutcome.NothingToFollow);
        result.Proposal.ShouldBeNull();
        home.Budget.Proposals.ShouldBeEmpty();
    }

    [Test]
    public void AReplacementThePreviewDoesNotShowTakingEffectIsDismissedToo()
    {
        Home home = SetUp();
        Follow(home, FoodActuals(home), SuggestionTrigger.VariableOverTrend);
        home.Budget.Override(home.Food.Id, 6, Rand(2000), June);
        Actuals moved = Actuals.From([Spend(3, home.Food, 3400), Spend(4, home.Food, 3400), Spend(5, home.Food, 3400)]);

        Follow(home, moved, SuggestionTrigger.VariableOverTrend).Outcome.ShouldBe(SuggestionOutcome.NothingToFollow);
        home.Budget.Proposals.ShouldBeEmpty();
    }

    [Test]
    public void ASuggestionTheRunNoLongerProducesIsDismissed()
    {
        Home home = SetUp();
        Follow(home, FoodActuals(home), SuggestionTrigger.VariableOverTrend);

        int dismissed = home.Budget.DismissSuggestionsNoLongerProduced(BudgetAggregate.RulesTriggers, []);

        dismissed.ShouldBe(1);
        home.Budget.Proposals.ShouldBeEmpty();
        home.Budget.DismissedSuggestions.ShouldHaveSingleItem().Trigger.ShouldBe(SuggestionTrigger.VariableOverTrend);
    }

    [Test]
    public void ASuggestionTheRunStillProducesIsKept()
    {
        Home home = SetUp();
        Follow(home, FoodActuals(home), SuggestionTrigger.VariableOverTrend);

        int dismissed = home.Budget.DismissSuggestionsNoLongerProduced(
            BudgetAggregate.RulesTriggers,
            [(home.Food.Id, SuggestionTrigger.VariableOverTrend)]);

        dismissed.ShouldBe(0);
        home.Budget.Proposals.ShouldHaveSingleItem();
    }

    [Test]
    public void ASuggestionAMemberHasWorkedOnIsNeverDismissedByTheAgent()
    {
        Home home = SetUp();
        Proposal first = Follow(home, FoodActuals(home), SuggestionTrigger.VariableOverTrend).Proposal!;
        home.Budget.RenameProposal(first.Id, "Food, my way");

        int dismissed = home.Budget.DismissSuggestionsNoLongerProduced(BudgetAggregate.RulesTriggers, []);

        dismissed.ShouldBe(0);
        home.Budget.Proposals.ShouldHaveSingleItem().Name.ShouldBe("Food, my way");
        home.Budget.DismissedSuggestions.ShouldBeEmpty();
    }

    [Test]
    public void APassOnlyDismissesTheTriggersItAnswers()
    {
        Home home = SetUp();
        Follow(home, FoodActuals(home), SuggestionTrigger.VariableOverTrend);

        home.Budget.DismissSuggestionsNoLongerProduced(BudgetAggregate.NetTriggers, []).ShouldBe(0);

        home.Budget.Proposals.ShouldHaveSingleItem();
    }

    [Test]
    public void ASuggestionTheAgentDismissedStaysAwayUntilTheLineIsDoingWorse()
    {
        Home home = SetUp();
        Follow(home, FoodActuals(home), SuggestionTrigger.VariableOverTrend);
        home.Budget.DismissSuggestionsNoLongerProduced(BudgetAggregate.RulesTriggers, []);

        Follow(home, FoodActuals(home), SuggestionTrigger.VariableOverTrend).Outcome.ShouldBe(SuggestionOutcome.Remembered);
        Finding wellWorse = Finding(home.Food, SuggestionTrigger.VariableOverTrend) with { Band = VarianceBand.WellWorse };
        home.Budget.Follow(wellWorse, FoodActuals(home), June).Value.Outcome.ShouldBe(SuggestionOutcome.Created);
    }

    private static SuggestionResult Follow(Home home, Actuals actuals, SuggestionTrigger trigger, Line? line = null) =>
        home.Budget.Follow(Finding(line ?? LineFor(home, trigger), trigger), actuals, June).Value;

    private static Line LineFor(Home home, SuggestionTrigger trigger) => trigger switch
    {
        SuggestionTrigger.FixedAmountChanged => home.Rates,
        SuggestionTrigger.ProvisionOver => home.Insurance,
        _ => home.Food
    };

    private static Finding Finding(Line line, SuggestionTrigger trigger) =>
        new(line.Id, line.Name, line.Direction, trigger, VarianceBand.Worse, $"{line.Name} is off plan.");

    private static Actuals FoodActuals(Home home) =>
        Actuals.From([Spend(3, home.Food, 3100), Spend(4, home.Food, 3100), Spend(5, home.Food, 3100)]);

    private static ActualSplit Spend(int month, Line line, decimal amount) =>
        new(line.Direction == LineDirection.Income ? PaymentKind.IncomePayment : PaymentKind.ExpensePayment, month, line.Id, null, amount);

    private static ActualSplit Unsorted(int month, Category category, decimal amount) =>
        new(PaymentKind.ExpensePayment, month, null, category.Id, amount);

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static Home SetUp()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category household = budget.AddCategory("Household", null).Value;
        Category pantry = budget.AddCategory("Pantry", household.Id).Value;
        Category pay = budget.AddCategory("Pay", null).Value;

        Line Add(Category category, string name, LineDirection direction, LineType type) => budget.AddLine(
            new NewLine(category.Id, name, direction, type, [new Payer(Wilma, 100)], Beneficiary.Household),
            new HashSet<UserId> { Wilma },
            new HashSet<BeneficiaryTagId>()).Value;

        Line rates = Add(pantry, "Rates", LineDirection.Expense, LineType.Fixed);
        Line food = Add(pantry, "Food", LineDirection.Expense, LineType.Variable);
        Line insurance = Add(pantry, "Insurance", LineDirection.Expense, LineType.Provision);
        Line trip = Add(pantry, "Trip", LineDirection.Expense, LineType.Event);
        Line salary = Add(pay, "Salary", LineDirection.Income, LineType.Fixed);

        budget.Commit(
            1,
            [
                new LineAmount(rates.Id, Rand(1000)),
                new LineAmount(food.Id, Rand(2500)),
                new LineAmount(insurance.Id, Rand(1000)),
                new LineAmount(salary.Id, Rand(25000))
            ],
            January);
        budget.SetEventAmount(trip.Id, 8, Rand(1000), January);

        return new Home(budget, pantry, rates, food, insurance, trip, salary);
    }

    private sealed record Home(
        BudgetAggregate Budget,
        Category Category,
        Line Rates,
        Line Food,
        Line Insurance,
        Line Trip,
        Line Salary);
}
