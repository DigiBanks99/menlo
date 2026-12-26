using Menlo.Api.Budget;
using Menlo.Api.Ui.Budgets;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget.Entities;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// What the "Once something happens" form shows: the triggers on offer, what is picked, and the changes the line has.
/// </summary>
public sealed class BudgetAdjustConditionalFormModelTests
{
    private const int Year = 2027;
    private static readonly DateOnly July = new(Year, 7, 1);

    private static PlanLineDto Line(params ConditionalChangeDto[] changes) =>
        new(Guid.NewGuid(), "Salary", LineDirection.Income, new decimal[12], 0, ConditionalChanges: changes);

    private static TriggerDto Trigger(string name, int month, TriggerState state = TriggerState.Expected) =>
        new(Guid.NewGuid(), name, month, state);

    private static ConditionalChangeDto Change(Guid trigger, decimal? percent = null, decimal? amount = null) =>
        new(Guid.NewGuid(), Guid.NewGuid(), trigger, percent, amount, []);

    [Test]
    public void TriggersAreOfferedEarliestMonthFirstWithANewTriggerLastAndTheFirstPicked()
    {
        TriggerDto school = Trigger("New school", 10);
        TriggerDto job = Trigger("New job", 8);

        BudgetAdjustConditionalFormModel model = BudgetAdjustConditionalFormModel.For(Year, Line(), [school, job], July);

        model.Choice.Triggers.Select(t => t.Label).ShouldBe(["New job, August 2027", "New school, October 2027", "A new trigger"]);
        model.Choice.Triggers.Select(t => t.Value).ShouldBe([job.Id.ToString(), school.Id.ToString(), "new"]);
        model.Choice.Trigger.ShouldBe(job.Id.ToString());
    }

    [Test]
    public void AYearWithNoTriggersOffersOnlyANewTriggerAndPicksIt()
    {
        BudgetAdjustConditionalFormModel model = BudgetAdjustConditionalFormModel.For(Year, Line(), [], July);

        model.Choice.Triggers.Select(t => t.Value).ShouldBe(["new"]);
        model.Choice.Trigger.ShouldBe("new");
        model.Changes.ShouldBeEmpty();
    }

    [Test]
    public void ATriggerThatHasHappenedSaysSo()
    {
        BudgetAdjustConditionalFormModel model = BudgetAdjustConditionalFormModel.For(
            Year,
            Line(),
            [Trigger("Bonus", 9, TriggerState.Realized)],
            July);

        model.Choice.Triggers[0].Label.ShouldBe("Bonus, September 2027 (happened)");
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("not-a-trigger")]
    [Arguments("00000000-0000-0000-0000-000000000000")]
    public void APickThatIsNotOnOfferFallsBackToTheFirstTrigger(string? picked)
    {
        TriggerDto job = Trigger("New job", 8);

        BudgetAdjustConditionalFormModel.For(Year, Line(), [job], July, trigger: picked).Choice.Trigger.ShouldBe(job.Id.ToString());
    }

    [Test]
    public void ANewTriggerPickIsKept()
    {
        TriggerDto job = Trigger("New job", 8);

        BudgetAdjustConditionalFormModel.For(Year, Line(), [job], July, trigger: "new").Choice.Trigger.ShouldBe("new");
    }

    [Test]
    public void ANewTriggersMonthsRunFromTheCurrentMonthAndAFrozenOrBadChoiceFallsBackToTheFirst()
    {
        BudgetAdjustConditionalFormModel model = BudgetAdjustConditionalFormModel.For(Year, Line(), [], July, newMonth: "3");
        BudgetAdjustConditionalFormModel bad = BudgetAdjustConditionalFormModel.For(Year, Line(), [], July, newMonth: "soon");
        BudgetAdjustConditionalFormModel chosen = BudgetAdjustConditionalFormModel.For(Year, Line(), [], July, newMonth: "11");

        model.Choice.Months.Select(m => m.Value).ShouldBe(["7", "8", "9", "10", "11", "12"]);
        model.Choice.NewMonth.ShouldBe("7");
        bad.Choice.NewMonth.ShouldBe("7");
        chosen.Choice.NewMonth.ShouldBe("11");
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("fraction")]
    public void AKindThatIsNeitherFallsBackToAPercentage(string? kind) =>
        BudgetAdjustConditionalFormModel.For(Year, Line(), [], July, kind: kind).Kind.ShouldBe("percent");

    [Test]
    public void WhatWasTypedComesBackAsItWasTyped()
    {
        BudgetAdjustConditionalFormModel model = BudgetAdjustConditionalFormModel.For(
            Year,
            Line(),
            [],
            July,
            newName: "  <b>Job</b>  ",
            kind: "amount",
            value: "1 5oo");

        model.Choice.NewName.ShouldBe("  <b>Job</b>  ");
        model.Kind.ShouldBe("amount");
        model.Value.ShouldBe("1 5oo");
    }

    [Test]
    public void AFreshFormHasNoErrorsAndNoMessage()
    {
        BudgetAdjustConditionalFormModel model = BudgetAdjustConditionalFormModel.For(Year, Line(), [], July);

        model.Errors.IsValid.ShouldBeTrue();
        model.Message.ShouldBeNull();
        model.Choice.NewName.ShouldBeEmpty();
        model.Value.ShouldBeEmpty();
    }

    [Test]
    public void AYearWithEveryMonthPassedSaysSoAndOffersNoMonths()
    {
        BudgetAdjustConditionalFormModel model = BudgetAdjustConditionalFormModel.For(Year, Line(), [], new DateOnly(Year + 1, 1, 1));

        model.Message.ShouldNotBeNull().ShouldContain("frozen");
        model.Choice.Months.ShouldBeEmpty();
        model.Choice.NewMonth.ShouldBeEmpty();
    }

    [Test]
    public void ErrorsAreCarriedToTheirFields()
    {
        FormErrors errors = FormErrors.None.Add("trigger", "Pick one.").Add("value", "Not a number.");

        BudgetAdjustConditionalFormModel model = BudgetAdjustConditionalFormModel.For(Year, Line(), [], July, errors: errors);

        model.Errors.For("trigger").ShouldBe("Pick one.");
        model.Errors.Has("value").ShouldBeTrue();
        model.Errors.Has("newName").ShouldBeFalse();
    }

    [Test]
    public void EachChangeIsListedWithItsRateWhatItFollowsAndARemoveButton()
    {
        TriggerDto job = Trigger("New job", 8);
        TriggerDto school = Trigger("New school", 10);
        ConditionalChangeDto percent = Change(job.Id, percent: 10m);
        ConditionalChangeDto amount = Change(school.Id, amount: -150m);
        PlanLineDto line = Line(percent, amount);

        IReadOnlyList<BudgetAdjustTriggeredChange> changes = BudgetAdjustConditionalFormModel.For(Year, line, [school, job], July).Changes;

        changes.Count.ShouldBe(2);
        changes[0].Text.ShouldBe("+10%");
        changes[0].When.ShouldBe("once New job happens, expected August 2027");
        changes[0].RemoveUrl.ShouldBe($"/budgets/{Year}/lines/{line.Id}/adjust/conditional/{percent.Id}");
        changes[0].RemoveLabel.ShouldBe("Remove the change that follows New job");
        changes[1].Text.ShouldBe("−R\u00a0150.00");
        changes[1].When.ShouldBe("once New school happens, expected October 2027");
    }

    [Test]
    public void AChangeWhoseTriggerIsNotInTheListSaysItHasGoneAndStillCanBeRemoved()
    {
        ConditionalChangeDto orphan = Change(Guid.NewGuid(), percent: -5m);

        BudgetAdjustTriggeredChange change = BudgetAdjustConditionalFormModel.For(Year, Line(orphan), [], July).Changes.Single();

        change.Text.ShouldBe("-5%");
        change.When.ShouldBe("once a trigger that has gone happens");
        change.RemoveLabel.ShouldBe("Remove the change that follows a trigger that has gone");
        change.RemoveUrl.ShouldEndWith(orphan.Id.ToString());
    }

    [Test]
    public void ALineThatWasReadWithoutItsChangesListsNone() =>
        BudgetAdjustConditionalFormModel.For(
            Year,
            new PlanLineDto(Guid.NewGuid(), "Salary", LineDirection.Income, new decimal[12], 0),
            [],
            July).Changes.ShouldBeEmpty();

    [Test]
    public void AFormIsAddressedUnderTheLinesAdjustPanel()
    {
        Guid line = Guid.NewGuid();

        BudgetAdjustConditionalFormModel.FormUrl(Year, line).ShouldBe($"/budgets/{Year}/lines/{line}/adjust/conditional");
        BudgetAdjustConditionalFormModel.For(Year, new PlanLineDto(line, "Salary", LineDirection.Income, new decimal[12], 0), [], July)
            .Action.ShouldBe($"/budgets/{Year}/lines/{line}/adjust/conditional");
    }
}
