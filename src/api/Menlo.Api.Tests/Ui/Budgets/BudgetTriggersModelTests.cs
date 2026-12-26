using Menlo.Api.Budget;
using Menlo.Api.Ui.Budgets;
using Menlo.Lib.Budget.Entities;
using Menlo.Ui.Components;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// What the side rail's Triggers section shows, and the forms in it, without a server. The current month is July 2026.
/// </summary>
public sealed class BudgetTriggersModelTests
{
    private static readonly DateOnly July2026 = new(2026, 7, 1);
    private const string Empty = "No triggers yet.";

    private static TriggerDto Trigger(string name, int month, TriggerState state = TriggerState.Expected) =>
        new(Guid.NewGuid(), name, month, state);

    [Test]
    public void TheTriggersAreListedEarliestMonthFirstThenByName()
    {
        TriggerDto[] triggers = [Trigger("New school", 9), Trigger("beta", 8), Trigger("Alpha", 8)];

        BudgetTriggersModel model = BudgetTriggersModel.For(2026, triggers, July2026, Empty);

        model.Items.Select(i => i.Name).ShouldBe(["Alpha", "beta", "New school"]);
        model.Empty.ShouldBeNull();
    }

    [Test]
    public void ATriggerStillExpectedInALaterMonthIsExpected()
    {
        BudgetTriggerItem item = BudgetTriggerItem.For(2026, Trigger("New school", 9), July2026);

        item.ShouldSatisfyAllConditions(
            i => i.StateLabel.ShouldBe("Expected"),
            i => i.StateTone.ShouldBe(MnlTone.Info),
            i => i.MonthName.ShouldBe("September 2026"),
            i => i.CanEdit.ShouldBeTrue(),
            i => i.CanRealize.ShouldBeTrue(),
            i => i.EditLabel.ShouldBe("Edit New school"),
            i => i.RealizeLabel.ShouldBe("Mark New school as happened"),
            i => i.EditUrl.ShouldBe($"/budgets/2026/triggers/{item.Id}/edit"),
            i => i.RealizeUrl.ShouldBe($"/budgets/2026/triggers/{item.Id}/realize"));
    }

    [Test]
    public void ATriggerExpectedInTheCurrentMonthIsNotOverdue() =>
        BudgetTriggerItem.For(2026, Trigger("New job", 7), July2026).StateLabel.ShouldBe("Expected");

    [Test]
    public void ATriggerStillExpectedInAMonthThatHasPassedIsOverdue()
    {
        BudgetTriggerItem item = BudgetTriggerItem.For(2026, Trigger("New job", 5), July2026);

        item.StateLabel.ShouldBe("Overdue");
        item.StateTone.ShouldBe(MnlTone.Warning);
        item.CanEdit.ShouldBeTrue();
        item.CanRealize.ShouldBeTrue();
    }

    [Test]
    public void ATriggerThatHappenedIsNeverOverdue()
    {
        BudgetTriggerItem item = BudgetTriggerItem.For(2026, Trigger("New job", 5, TriggerState.Realized), July2026);

        item.StateLabel.ShouldBe("Happened");
        item.StateTone.ShouldBe(MnlTone.Success);
        item.CanEdit.ShouldBeFalse();
        item.CanRealize.ShouldBeFalse();
    }

    [Test]
    public void ATriggerThatHappenedCanBePutBackWhileItsYearHasAnOpenMonth()
    {
        BudgetTriggerItem item = BudgetTriggerItem.For(2026, Trigger("New job", 5, TriggerState.Realized), July2026);

        item.ShouldSatisfyAllConditions(
            i => i.CanPutBack.ShouldBeTrue(),
            i => i.NotHappenedLabel.ShouldBe("Not happened"),
            i => i.NotHappenedUrl.ShouldBe($"/budgets/2026/triggers/{item.Id}/not-happened"));
    }

    [Test]
    public void ATriggerStillExpectedCannotBePutBack() =>
        BudgetTriggerItem.For(2026, Trigger("New job", 9), July2026).CanPutBack.ShouldBeFalse();

    [Test]
    public void ATriggerThatHappenedInAnEarlierYearCannotBePutBack() =>
        BudgetTriggerItem.For(2025, Trigger("New job", 5, TriggerState.Realized), July2026).CanPutBack.ShouldBeFalse();

    [Test]
    public void AYearWithNoTriggersSaysSoButStillOffersTheForm()
    {
        BudgetTriggersModel model = BudgetTriggersModel.For(2026, [], July2026, Empty);

        model.Items.ShouldBeEmpty();
        model.Empty.ShouldBe(Empty);
        model.Add.Message.ShouldBeNull();
    }

    [Test]
    public void TheAddFormOffersTheCurrentMonthToDecember()
    {
        BudgetTriggerAddFormModel form = BudgetTriggerAddFormModel.For(2026, July2026);

        form.Months.Select(m => m.Value).ShouldBe(["7", "8", "9", "10", "11", "12"]);
        form.Month.ShouldBe("7");
        form.Action.ShouldBe("/budgets/2026/triggers");
        form.Name.ShouldBeEmpty();
        form.Errors.IsValid.ShouldBeTrue();
    }

    [Test]
    [Arguments("3")]
    [Arguments("13")]
    [Arguments("soon")]
    [Arguments("")]
    public void TheAddFormFallsBackToTheFirstMonthForAMonthItDoesNotOffer(string month) =>
        BudgetTriggerAddFormModel.For(2026, July2026, "New job", month).ShouldSatisfyAllConditions(
            f => f.Month.ShouldBe("7"),
            f => f.Name.ShouldBe("New job"));

    [Test]
    public void TheAddFormKeepsAMonthItOffers() =>
        BudgetTriggerAddFormModel.For(2026, July2026, "New job", "10").Month.ShouldBe("10");

    [Test]
    public void AYearThatHasPassedHasNothingToExpectInAndNoMonths()
    {
        BudgetTriggerAddFormModel form = BudgetTriggerAddFormModel.For(2025, July2026);

        form.Months.ShouldBeEmpty();
        form.Month.ShouldBeEmpty();
        form.Message.ShouldNotBeNull().ShouldContain("2025");
    }

    [Test]
    public void TheEditFormStartsWithTheTriggersOwnNameAndMonth()
    {
        TriggerDto trigger = Trigger("New school", 9);

        BudgetTriggerEditFormModel form = BudgetTriggerEditFormModel.For(2026, trigger, July2026);

        form.ShouldSatisfyAllConditions(
            f => f.Name.ShouldBe("New school"),
            f => f.Month.ShouldBe("9"),
            f => f.Months.Select(m => m.Value).ShouldBe(["7", "8", "9", "10", "11", "12"]),
            f => f.Action.ShouldBe($"/budgets/2026/triggers/{trigger.Id}"),
            f => f.CancelUrl.ShouldBe($"/budgets/2026/triggers/{trigger.Id}"));
    }

    [Test]
    public void TheEditFormOffersTheMonthAnOverdueTriggerIsInSoARenameDoesNotMoveIt()
    {
        BudgetTriggerEditFormModel form = BudgetTriggerEditFormModel.For(2026, Trigger("New job", 5), July2026);

        form.Months.Select(m => m.Value).ShouldBe(["5", "7", "8", "9", "10", "11", "12"]);
        form.Month.ShouldBe("5");
    }

    [Test]
    public void TheEditFormDoesNotOfferAnotherMonthThatHasPassed()
    {
        BudgetTriggerEditFormModel form = BudgetTriggerEditFormModel.For(2026, Trigger("New job", 9), July2026, month: "3");

        form.Months.Select(m => m.Value).ShouldNotContain("3");
        form.Month.ShouldBe("9");
    }

    [Test]
    public void TheEditFormKeepsWhatWasTypedWithItsErrors()
    {
        BudgetTriggerEditFormModel form = BudgetTriggerEditFormModel.For(
            2026,
            Trigger("New job", 9),
            July2026,
            " ",
            "10",
            Menlo.Api.Ui.Shared.FormErrors.None.Add("name", "A trigger needs a name."));

        form.Name.ShouldBe(" ");
        form.Month.ShouldBe("10");
        form.Errors.For("name").ShouldBe("A trigger needs a name.");
    }

    [Test]
    public void OnlyTheTriggersSectionCarriesTriggersAndOnlyWhenTheyAreLoaded()
    {
        BudgetPageModel loaded = BudgetPageModel.Create(
            new BudgetQuery(2026, "triggers"), exists: true, July2026, triggers: [Trigger("New job", 9)]);
        BudgetPageModel notLoaded = BudgetPageModel.Create(new BudgetQuery(2026, "triggers"), exists: true, July2026);

        loaded.Rail.Where(i => i.Triggers is not null).Select(i => i.Section.Key).ShouldBe(["triggers"]);
        notLoaded.Rail.ShouldAllBe(i => i.Triggers == null);
    }
}
