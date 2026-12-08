using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget.Entities;

/// <summary>
/// A budget's proposals: creating, renaming and dismissing them, and year copy.
/// </summary>
public sealed class BudgetProposalTests
{
    [Test]
    public void CreatingAProposalKeepsItNamedInTheBudget()
    {
        BudgetAggregate budget = NewBudget();

        Result<Proposal, BudgetError> result = budget.CreateProposal("  Move to the new school  ");

        ItShouldTrimTheName();
        ItShouldBeInTheBudget();
        ItShouldAnnounceIt();

        void ItShouldTrimTheName() => result.Value.Name.ShouldBe("Move to the new school");

        void ItShouldBeInTheBudget() => budget.Proposals.ShouldHaveSingleItem().Id.ShouldBe(result.Value.Id);

        void ItShouldAnnounceIt() => budget.DomainEvents.OfType<ProposalCreatedEvent>().ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            e => e.BudgetId.ShouldBe(budget.Id),
            e => e.ProposalId.ShouldBe(result.Value.Id));
    }

    [Test]
    public void TwoProposalsCanShareAName()
    {
        BudgetAggregate budget = NewBudget();

        budget.CreateProposal("Holiday").IsSuccess.ShouldBeTrue();
        budget.CreateProposal("Holiday").IsSuccess.ShouldBeTrue();

        budget.Proposals.Count.ShouldBe(2);
    }

    [Test]
    public void AProposalCanHaveANameAtTheLimit()
    {
        BudgetAggregate budget = NewBudget();

        Result<Proposal, BudgetError> result = budget.CreateProposal(new string('a', Proposal.MaxNameLength));

        result.IsSuccess.ShouldBeTrue();
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("   ")]
    public void AProposalNeedsAName(string? name)
    {
        BudgetAggregate budget = NewBudget();

        Result<Proposal, BudgetError> result = budget.CreateProposal(name);

        ItShouldBeRefused();
        ItShouldNotAddOrAnnounceAnything();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<InvalidProposalNameError>().Name.ShouldBe(name);

        void ItShouldNotAddOrAnnounceAnything() => budget.ShouldSatisfyAllConditions(
            b => b.Proposals.ShouldBeEmpty(),
            b => b.DomainEvents.OfType<ProposalCreatedEvent>().ShouldBeEmpty());
    }

    [Test]
    public void AProposalNameCantBeLongerThanTheLimit()
    {
        BudgetAggregate budget = NewBudget();

        Result<Proposal, BudgetError> result = budget.CreateProposal(new string('a', Proposal.MaxNameLength + 1));

        result.Error.ShouldBeOfType<InvalidProposalNameError>();
        budget.Proposals.ShouldBeEmpty();
    }

    [Test]
    public void RenamingAProposalKeepsItsIdentity()
    {
        BudgetAggregate budget = NewBudget();
        Proposal proposal = budget.CreateProposal("Holiday").Value;
        ProposalId id = proposal.Id;

        Result<Proposal, BudgetError> result = budget.RenameProposal(id, "  Long holiday ");

        result.Value.ShouldSatisfyAllConditions(
            p => p.Id.ShouldBe(id),
            p => p.Name.ShouldBe("Long holiday"));
        budget.DomainEvents.OfType<ProposalRenamedEvent>().ShouldHaveSingleItem().ProposalId.ShouldBe(id);
    }

    [Test]
    public void RenamingAProposalToItsOwnNameChangesNothing()
    {
        BudgetAggregate budget = NewBudget();
        Proposal proposal = budget.CreateProposal("Holiday").Value;

        Result<Proposal, BudgetError> result = budget.RenameProposal(proposal.Id, " Holiday ");

        result.IsSuccess.ShouldBeTrue();
        budget.DomainEvents.OfType<ProposalRenamedEvent>().ShouldBeEmpty();
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("   ")]
    public void ARenamedProposalNeedsAName(string? name)
    {
        BudgetAggregate budget = NewBudget();
        Proposal proposal = budget.CreateProposal("Holiday").Value;

        Result<Proposal, BudgetError> result = budget.RenameProposal(proposal.Id, name);

        result.Error.ShouldBeOfType<InvalidProposalNameError>();
        proposal.Name.ShouldBe("Holiday");
        budget.DomainEvents.OfType<ProposalRenamedEvent>().ShouldBeEmpty();
    }

    [Test]
    public void ARenamedProposalNameCantBeLongerThanTheLimit()
    {
        BudgetAggregate budget = NewBudget();
        Proposal proposal = budget.CreateProposal("Holiday").Value;

        Result<Proposal, BudgetError> result = budget.RenameProposal(proposal.Id, new string('a', Proposal.MaxNameLength + 1));

        result.Error.ShouldBeOfType<InvalidProposalNameError>();
        proposal.Name.ShouldBe("Holiday");
    }

    [Test]
    public void DismissingAProposalDeletesOnlyThatProposal()
    {
        BudgetAggregate budget = NewBudget();
        Proposal keep = budget.CreateProposal("Keep").Value;
        Proposal dismiss = budget.CreateProposal("Dismiss").Value;

        UnitResult<BudgetError> result = budget.DismissProposal(dismiss.Id);

        result.IsSuccess.ShouldBeTrue();
        budget.Proposals.ShouldHaveSingleItem().Id.ShouldBe(keep.Id);
        budget.DomainEvents.OfType<ProposalDismissedEvent>().ShouldHaveSingleItem().ProposalId.ShouldBe(dismiss.Id);
    }

    [Test]
    public void ADismissedProposalCantBeRenamedOrDismissedAgain()
    {
        BudgetAggregate budget = NewBudget();
        Proposal proposal = budget.CreateProposal("Holiday").Value;
        budget.DismissProposal(proposal.Id);

        budget.RenameProposal(proposal.Id, "Back").Error.ShouldBeOfType<ProposalNotFoundError>();
        budget.DismissProposal(proposal.Id).Error.ShouldBeOfType<ProposalNotFoundError>();
        budget.Proposals.ShouldBeEmpty();
    }

    [Test]
    public void AProposalTheBudgetDoesntHaveIsNotFound()
    {
        BudgetAggregate budget = NewBudget();
        budget.CreateProposal("Holiday");
        ProposalId missing = ProposalId.NewId();

        budget.RenameProposal(missing, "Name").Error.ShouldBeOfType<ProposalNotFoundError>().ProposalId.ShouldBe(missing);
        budget.DismissProposal(missing).Error.ShouldBeOfType<ProposalNotFoundError>();
        budget.Proposals.ShouldHaveSingleItem().Name.ShouldBe("Holiday");
    }

    [Test]
    public void AProposalOfAnotherBudgetCantBeChanged()
    {
        BudgetAggregate budget = NewBudget();
        BudgetAggregate other = BudgetAggregate.Create(2028).Value;
        Proposal foreign = other.CreateProposal("Theirs").Value;

        budget.RenameProposal(foreign.Id, "Mine").Error.ShouldBeOfType<ProposalNotFoundError>();
        budget.DismissProposal(foreign.Id).Error.ShouldBeOfType<ProposalNotFoundError>();
        other.Proposals.ShouldHaveSingleItem().Name.ShouldBe("Theirs");
    }

    [Test]
    public void YearCopyCarriesProposalsAsNewProposalsWithTheirNames()
    {
        BudgetAggregate budget = NewBudget();
        Proposal holiday = budget.CreateProposal("Holiday").Value;

        BudgetAggregate next = budget.CopyToNextYear().Value;

        next.Proposals.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            p => p.Name.ShouldBe("Holiday"),
            p => p.Id.ShouldNotBe(holiday.Id),
            p => p.BudgetId.ShouldBe(next.Id));
        budget.Proposals.ShouldHaveSingleItem().Id.ShouldBe(holiday.Id);
    }

    [Test]
    public void YearCopyOfABudgetWithoutProposalsHasNone()
    {
        BudgetAggregate next = NewBudget().CopyToNextYear().Value;

        next.Proposals.ShouldBeEmpty();
    }

    [Test]
    public void DismissingAProposalAfterYearCopyLeavesNextYearsCopy()
    {
        BudgetAggregate budget = NewBudget();
        Proposal holiday = budget.CreateProposal("Holiday").Value;
        BudgetAggregate next = budget.CopyToNextYear().Value;

        budget.DismissProposal(holiday.Id);

        budget.Proposals.ShouldBeEmpty();
        next.Proposals.ShouldHaveSingleItem().Name.ShouldBe("Holiday");
    }

    [Test]
    public void AProposalIdPrintsAsItsGuid()
    {
        ProposalId id = ProposalId.NewId();

        id.ToString().ShouldBe(id.Value.ToString());
    }

    private static BudgetAggregate NewBudget() => BudgetAggregate.Create(2027).Value;
}
