using Menlo.Api.Budget;
using Menlo.Api.Ui.Budgets;
using Menlo.Lib.Budget.Entities;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// What the side rail's Proposals section shows, and the forms in it, without a server.
/// </summary>
public sealed class BudgetProposalsModelTests
{
    private const string Empty = "No proposals yet.";

    private static ProposalDto Proposal(string name, int changes = 0) =>
        new(
            Guid.NewGuid(),
            name,
            [.. Enumerable.Range(0, changes).Select(_ => new ProposalChangeDto(
                Guid.NewGuid(), ProposalChangeKind.DatedChange, Guid.NewGuid(), 8, 100m, null, null, null))]);

    [Test]
    public void TheProposalsAreListedByNameWithoutRegardToCase()
    {
        ProposalDto[] proposals = [Proposal("School"), Proposal("beta"), Proposal("Alpha")];

        BudgetProposalsModel model = BudgetProposalsModel.For(2026, proposals, Empty);

        model.Items.Select(i => i.Name).ShouldBe(["Alpha", "beta", "School"]);
        model.Empty.ShouldBeNull();
    }

    [Test]
    public void AYearWithNoProposalsSaysSoButStillOffersTheForm()
    {
        BudgetProposalsModel model = BudgetProposalsModel.For(2026, [], Empty);

        model.Items.ShouldBeEmpty();
        model.Empty.ShouldBe(Empty);
        model.Add.Action.ShouldBe("/budgets/2026/proposals");
    }

    [Test]
    public void ARowCarriesItsAddressesAndLabels()
    {
        ProposalDto proposal = Proposal("New school");

        BudgetProposalItem item = BudgetProposalItem.For(2026, proposal);

        item.ShouldSatisfyAllConditions(
            i => i.Id.ShouldBe(proposal.Id),
            i => i.Name.ShouldBe("New school"),
            i => i.EditUrl.ShouldBe($"/budgets/2026/proposals/{proposal.Id}/edit"),
            i => i.DropUrl.ShouldBe($"/budgets/2026/proposals/{proposal.Id}"),
            i => i.EditLabel.ShouldBe("Rename New school"),
            i => i.DropLabel.ShouldBe("Drop New school"),
            i => i.DropConfirm.ShouldContain("New school"));
    }

    [Test]
    [Arguments(0, "No changes yet")]
    [Arguments(1, "1 change")]
    [Arguments(2, "2 changes")]
    [Arguments(12, "12 changes")]
    public void ARowSaysHowManyChangesTheProposalHolds(int changes, string expected) =>
        BudgetProposalItem.For(2026, Proposal("New school", changes)).ChangeSummary.ShouldBe(expected);

    [Test]
    public void AProposalWithoutAChangeListHoldsNoChanges() =>
        BudgetProposalItem.For(2026, new ProposalDto(Guid.NewGuid(), "New school")).ChangeSummary.ShouldBe("No changes yet");

    [Test]
    public void TheAddFormKeepsWhatWasTyped()
    {
        BudgetProposalAddFormModel empty = BudgetProposalAddFormModel.For(2026);
        BudgetProposalAddFormModel typed = BudgetProposalAddFormModel.For(2026, "New school");

        empty.Name.ShouldBeEmpty();
        empty.Errors.IsValid.ShouldBeTrue();
        typed.Name.ShouldBe("New school");
    }

    [Test]
    public void TheEditFormStartsWithTheProposalsNameAndKeepsWhatWasTyped()
    {
        ProposalDto proposal = Proposal("New school");

        BudgetProposalEditFormModel own = BudgetProposalEditFormModel.For(2026, proposal);
        BudgetProposalEditFormModel typed = BudgetProposalEditFormModel.For(2026, proposal, "");

        own.ShouldSatisfyAllConditions(
            f => f.Name.ShouldBe("New school"),
            f => f.Action.ShouldBe($"/budgets/2026/proposals/{proposal.Id}"),
            f => f.CancelUrl.ShouldBe($"/budgets/2026/proposals/{proposal.Id}"));
        typed.Name.ShouldBeEmpty();
    }

    [Test]
    public void OnlyTheOpenProposalsSectionGetsTheProposals()
    {
        BudgetQuery query = new(2026, BudgetRailSection.ProposalsKey);

        BudgetPageModel page = BudgetPageModel.Create(
            query, true, [2026], new DateOnly(2026, 7, 1), proposals: [Proposal("New school")]);

        page.Rail.Single(i => i.Section.Key == BudgetRailSection.ProposalsKey).Proposals!.Items.Single().Name.ShouldBe("New school");
        page.Rail.Where(i => i.Section.Key != BudgetRailSection.ProposalsKey).ShouldAllBe(i => i.Proposals == null);
    }
}
