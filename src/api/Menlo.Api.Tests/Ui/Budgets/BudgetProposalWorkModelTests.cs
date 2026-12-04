using Menlo.Api.Budget;
using Menlo.Api.Ui.Budgets;
using Menlo.Lib.Budget.Entities;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// What working on a proposal changes in the budget page's models, without a server: the rail's rows, the banner, and
/// the grid's struck-through amounts.
/// </summary>
public sealed class BudgetProposalWorkModelTests
{
    private static readonly DateOnly July2026 = new(2026, 7, 1);

    private static ProposalDto Proposal(string name) => new(Guid.NewGuid(), name);

    private static decimal[] Months(params (int From, decimal Amount)[] steps) =>
        [.. Enumerable.Range(1, 12).Select(month => steps.LastOrDefault(s => s.From <= month).Amount)];

    private static PlanLineDto Line(decimal[] months, decimal[]? stored = null, Guid? proposalId = null) =>
        new(Guid.NewGuid(), "Rates", LineDirection.Expense, months, months.Sum(), StoredMonths: stored, ProposalId: proposalId);

    [Test]
    public void TheProposalBeingWorkedOnStopsWorkInsteadOfStartingIt()
    {
        ProposalDto proposal = Proposal("New school");

        BudgetProposalItem item = BudgetProposalItem.For(2026, proposal, isWorking: true);

        item.ShouldSatisfyAllConditions(
            i => i.IsWorking.ShouldBeTrue(),
            i => i.Working.ShouldBe("true"),
            i => i.WorkUrl.ShouldBe("/budgets/2026/proposals/work"),
            i => i.WorkLabel.ShouldBe("Stop working on New school"));
    }

    [Test]
    public void AProposalNotBeingWorkedOnOffersWorkOnIt()
    {
        ProposalDto proposal = Proposal("New school");

        BudgetProposalItem item = BudgetProposalItem.For(2026, proposal);

        item.ShouldSatisfyAllConditions(
            i => i.IsWorking.ShouldBeFalse(),
            i => i.Working.ShouldBe("false"),
            i => i.WorkUrl.ShouldBe($"/budgets/2026/proposals/{proposal.Id}/work"),
            i => i.WorkLabel.ShouldBe("Work on New school"));
    }

    [Test]
    public void OnlyTheProposalBeingWorkedOnIsMarked()
    {
        ProposalDto school = Proposal("New school");
        ProposalDto zoo = Proposal("Zoo trip");

        BudgetProposalsModel model = BudgetProposalsModel.For(2026, [school, zoo], "None", school.Id);

        model.Items.Single(i => i.IsWorking).Id.ShouldBe(school.Id);
        model.Items.Count(i => i.IsWorking).ShouldBe(1);
    }

    [Test]
    public void NoProposalIsMarkedWhileNoneIsWorkedOn()
    {
        BudgetProposalsModel model = BudgetProposalsModel.For(2026, [Proposal("New school"), Proposal("Zoo trip")], "None");

        model.Items.ShouldAllBe(i => !i.IsWorking);
    }

    [Test]
    public void NoProposalIsMarkedWhenTheOneWorkedOnIsNotInTheList()
    {
        BudgetProposalsModel model = BudgetProposalsModel.For(2026, [Proposal("New school")], "None", Guid.NewGuid());

        model.Items.ShouldAllBe(i => !i.IsWorking);
    }

    [Test]
    public void TheBannerNamesTheProposalAndStopsWorkingOnIt()
    {
        BudgetWorkBannerModel banner = BudgetWorkBannerModel.For(2026, Proposal("New school"));

        banner.ShouldSatisfyAllConditions(
            b => b.Title.ShouldBe("Working on New school"),
            b => b.Message.ShouldContain("Saves go into this proposal, not the plan."),
            b => b.StopUrl.ShouldBe("/budgets/2026/proposals/work"),
            b => b.StopLabel.ShouldBe("Stop working"));
    }

    [Test]
    public void ThePageHasTheBannerOnlyWhileAProposalIsWorkedOn()
    {
        BudgetQuery query = new(2026);

        BudgetPageModel working = BudgetPageModel.Create(query, true, [2026], July2026, working: Proposal("New school"));
        BudgetPageModel plan = BudgetPageModel.Create(query, true, [2026], July2026);

        working.Working!.Name.ShouldBe("New school");
        plan.Working.ShouldBeNull();
    }

    [Test]
    public void TheRailMarksTheProposalBeingWorkedOn()
    {
        ProposalDto school = Proposal("New school");

        BudgetPageModel page = BudgetPageModel.Create(
            new BudgetQuery(2026, BudgetRailSection.ProposalsKey), true, [2026], July2026, proposals: [school], working: school);

        page.OpenSection!.Proposals!.Items.Single().IsWorking.ShouldBeTrue();
    }

    [Test]
    public void AMonthTheProposalChangesShowsThePlansAmount()
    {
        decimal[] stored = Months((7, 1000m));
        decimal[] previewed = Months((7, 1000m), (9, 1500m));

        BudgetLineRow row = BudgetLineRow.From(Line(previewed, stored), "top");

        row.WasIn(7).ShouldBeNull();
        row.WasIn(8).ShouldBe(row.Months[7]);
        row.WasIn(11).ShouldBe(row.Months[7]);
        row.Months[8].ShouldNotBe(row.Months[7]);
        row.WasTotal.ShouldNotBeNull();
        row.ProposedLabel.ShouldBeNull();
        row.Proposed.ShouldBe("false");
    }

    [Test]
    public void ALineTheProposalLeavesAsItIsStrikesNothingThrough()
    {
        decimal[] months = Months((7, 1000m));

        BudgetLineRow row = BudgetLineRow.From(Line(months, months), "top");

        row.Was.ShouldBeNull();
        row.WasTotal.ShouldBeNull();
        Enumerable.Range(0, 12).ShouldAllBe(i => row.WasIn(i) == null);
    }

    [Test]
    public void ALineOfTheStoredPlanStrikesNothingThrough()
    {
        BudgetLineRow row = BudgetLineRow.From(Line(Months((7, 1000m))), "top");

        row.Was.ShouldBeNull();
        row.WasTotal.ShouldBeNull();
        row.WasIn(0).ShouldBeNull();
        row.WasIn(99).ShouldBeNull();
    }

    [Test]
    public void AChangeThatKeepsTheTotalStrikesTheMonthsButNotTheTotal()
    {
        decimal[] stored = Months((7, 1000m));
        decimal[] previewed = [.. stored];
        previewed[8] = 1500m;
        previewed[9] = 500m;

        BudgetLineRow row = BudgetLineRow.From(Line(previewed, stored), "top");

        row.WasIn(8).ShouldNotBeNull();
        row.WasIn(9).ShouldNotBeNull();
        row.WasTotal.ShouldBeNull();
    }

    [Test]
    public void ALineNewInTheProposalSaysSo()
    {
        BudgetLineRow row = BudgetLineRow.From(Line(Months((8, 450m)), proposalId: Guid.NewGuid()), "child");

        row.ProposedLabel.ShouldBe("New in the proposal");
        row.Proposed.ShouldBe("true");
        row.Was.ShouldBeNull();
    }

    [Test]
    public void WhatAProposalCantHoldSaysHowToSaveItToThePlan()
    {
        string message = BudgetWork.CantHold("A yearly change", Proposal("New school"));

        message.ShouldBe("A yearly change can't go into a proposal. Stop working on New school to save it to the plan.");
    }
}
