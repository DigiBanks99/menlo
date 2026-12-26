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
/// A who-pays change staged into a proposal: staged, previewed, clashing, committed and carried to next year, with the
/// current month pinned to May 2027.
/// </summary>
public sealed class BudgetPayersChangeProposalTests
{
    private static readonly UserId Anna = UserId.NewId();
    private static readonly UserId Ben = UserId.NewId();
    private static readonly DateOnly May2027 = new(2027, 5, 1);

    private static IReadOnlySet<UserId> Members { get; } = new HashSet<UserId> { Anna, Ben };

    private static IReadOnlySet<BeneficiaryTagId> Tags { get; } = new HashSet<BeneficiaryTagId>();

    // ---- staging

    [Test]
    public void AWhoPaysChangeIsStagedIntoTheProposalAndLeavesTheLineAlone()
    {
        Fixture f = NewFixture();

        Result<ProposalChange, BudgetError> result = f.Budget.StagePayersChange(
            f.Proposal.Id, f.Water.Id, 6, [new Payer(Anna, 50), new Payer(Ben, 50)], Members);

        f.Proposal.Changes.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            c => c.Id.ShouldBe(result.Value.Id),
            c => c.Kind.ShouldBe(ProposalChangeKind.PayersChange),
            c => c.LineId.ShouldBe(f.Water.Id),
            c => c.Month.ShouldBe(6),
            c => c.Amount.ShouldBeNull(),
            c => c.Payers.ShouldBe([new Payer(Anna, 50), new Payer(Ben, 50)]));
        f.Water.PayerChanges.ShouldBeEmpty();
        f.Water.Payers.ShouldBe([new Payer(Anna, 100)]);
        f.Budget.DomainEvents.OfType<ProposalChangeStagedEvent>().ShouldHaveSingleItem().ProposalChangeId.ShouldBe(result.Value.Id);
    }

    [Test]
    public void AWhoPaysChangeCanStartBeforeTheCurrentMonth()
    {
        Fixture f = NewFixture();

        f.Budget.StagePayersChange(f.Proposal.Id, f.Water.Id, 2, [new Payer(Ben, 100)], Members).IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void StagingTheSameLineAndMonthAgainReplacesThePayers()
    {
        Fixture f = NewFixture();
        ProposalChange first = f.Budget.StagePayersChange(f.Proposal.Id, f.Water.Id, 6, [new Payer(Ben, 100)], Members).Value;

        ProposalChange again = f.Budget.StagePayersChange(f.Proposal.Id, f.Water.Id, 6, [new Payer(Anna, 70), new Payer(Ben, 30)], Members).Value;

        again.Id.ShouldBe(first.Id);
        f.Proposal.Changes.ShouldHaveSingleItem().Payers.ShouldBe([new Payer(Anna, 70), new Payer(Ben, 30)]);
    }

    [Test]
    public void ASplitThatDoesNotAddUpTo100IsRefused()
    {
        Fixture f = NewFixture();

        Result<ProposalChange, BudgetError> result = f.Budget.StagePayersChange(
            f.Proposal.Id, f.Water.Id, 6, [new Payer(Anna, 60), new Payer(Ben, 30)], Members);

        result.Error.ShouldBeOfType<InvalidPayersError>();
        f.Proposal.Changes.ShouldBeEmpty();
    }

    [Test]
    public void APayerWhoHasNotSignedInIsRefused()
    {
        Fixture f = NewFixture();
        UserId stranger = UserId.NewId();

        Result<ProposalChange, BudgetError> result = f.Budget.StagePayersChange(
            f.Proposal.Id, f.Water.Id, 6, [new Payer(stranger, 100)], Members);

        result.Error.ShouldBeOfType<PayerNotAMemberError>().UserId.ShouldBe(stranger);
    }

    [Test]
    [Arguments(0)]
    [Arguments(13)]
    public void AMonthOutsideTheYearIsRefused(int month)
    {
        Fixture f = NewFixture();

        f.Budget.StagePayersChange(f.Proposal.Id, f.Water.Id, month, [new Payer(Ben, 100)], Members)
            .Error.ShouldBeOfType<InvalidMonthError>();
    }

    [Test]
    public void AProposalOrLineTheBudgetDoesNotHaveIsRefused()
    {
        Fixture f = NewFixture();

        f.Budget.StagePayersChange(ProposalId.NewId(), f.Water.Id, 6, [new Payer(Ben, 100)], Members)
            .Error.ShouldBeOfType<ProposalNotFoundError>();
        f.Budget.StagePayersChange(f.Proposal.Id, LineId.NewId(), 6, [new Payer(Ben, 100)], Members)
            .Error.ShouldBeOfType<LineNotFoundError>();
    }

    [Test]
    public void AWhoPaysChangeToANewLineOfTheSameProposalIsStaged()
    {
        Fixture f = NewFixture();
        ProposalChange gym = f.Budget.StageNewLine(
            f.Proposal.Id,
            new NewLine(f.Home.Id, "Gym", LineDirection.Expense, LineType.Fixed, [new Payer(Anna, 100)], Beneficiary.Household),
            Members,
            Tags).Value;

        f.Budget.StagePayersChange(f.Proposal.Id, gym.NewLineId!.Value, 6, [new Payer(Ben, 100)], Members)
            .Value.LineId.ShouldBe(gym.NewLineId);
        Proposal other = f.Budget.CreateProposal("Other").Value;
        f.Budget.StagePayersChange(other.Id, gym.NewLineId!.Value, 6, [new Payer(Ben, 100)], Members)
            .Error.ShouldBeOfType<LineNotFoundError>();
    }

    // ---- preview

    [Test]
    public void APreviewShowsWhoPaysFromTheChangesMonthAndKeepsTheAmounts()
    {
        Fixture f = NewFixture();
        f.Budget.StagePayersChange(f.Proposal.Id, f.Water.Id, 6, [new Payer(Anna, 50), new Payer(Ben, 50)], Members);

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id], May2027).Value;

        PreviewedLine water = preview.Lines.ShouldHaveSingleItem();
        water.Id.ShouldBe(f.Water.Id);
        water.Months.ShouldAllBe(m => m.Amount.Amount == 500m && !m.IsProposed);
        water.Payers.Count.ShouldBe(12);
        water.Payers.Where(p => p.Month < 6).ShouldAllBe(p => !p.IsProposed && p.Payers.Count == 1 && p.Payers[0].UserId == Anna);
        water.Payers.Where(p => p.Month >= 6).ShouldAllBe(p => p.IsProposed && p.Payers.Count == 2);
        f.Water.PayerChanges.ShouldBeEmpty();
    }

    [Test]
    public void AWhoPaysChangeStagedBeforeTheCurrentMonthStartsInItAndFrozenMonthsKeepTheirPayers()
    {
        Fixture f = NewFixture();
        f.Budget.StagePayersChange(f.Proposal.Id, f.Water.Id, 2, [new Payer(Ben, 100)], Members);

        PreviewedLine water = f.Budget.Preview([f.Proposal.Id], May2027).Value.Lines.ShouldHaveSingleItem();

        water.Payers.Where(p => p.Month < 5).ShouldAllBe(p => !p.IsProposed && p.Payers[0].UserId == Anna);
        water.Payers.Where(p => p.Month >= 5).ShouldAllBe(p => p.IsProposed && p.Payers[0].UserId == Ben);
    }

    [Test]
    public void AProposedSplitStandsUntilALaterStoredSplitStarts()
    {
        Fixture f = NewFixture();
        f.Budget.SetPayers(f.Water.Id, 9, [new Payer(Anna, 100)], May2027, Members);
        f.Budget.StagePayersChange(f.Proposal.Id, f.Water.Id, 6, [new Payer(Ben, 100)], Members);

        PreviewedLine water = f.Budget.Preview([f.Proposal.Id], May2027).Value.Lines.ShouldHaveSingleItem();

        water.Payers.Where(p => p.Month is >= 6 and <= 8).ShouldAllBe(p => p.IsProposed && p.Payers[0].UserId == Ben);
        water.Payers.Where(p => p.Month >= 9).ShouldAllBe(p => !p.IsProposed && p.Payers[0].UserId == Anna);
    }

    [Test]
    public void APersonalViewInAPreviewSharesTheLineByTheProposedSplit()
    {
        Fixture f = NewFixture();
        f.Budget.StagePayersChange(f.Proposal.Id, f.Water.Id, 6, [new Payer(Anna, 50), new Payer(Ben, 50)], Members);
        PlanPreview preview = f.Budget.Preview([f.Proposal.Id], May2027).Value;

        BudgetView anna = BudgetView.Personal(f.Budget, Anna, MemberActuals.None, preview);
        BudgetView ben = BudgetView.Personal(f.Budget, Ben, MemberActuals.None, preview);
        BudgetView stored = BudgetView.Personal(f.Budget, Anna, MemberActuals.None);

        anna.Lines.Single(l => l.LineId == f.Water.Id).Planned.ShouldBe([500m, 500m, 500m, 500m, 500m, 250m, 250m, 250m, 250m, 250m, 250m, 250m]);
        ben.Lines.Single(l => l.LineId == f.Water.Id).Planned.Take(5).ShouldAllBe(a => a == 0m);
        ben.Lines.Single(l => l.LineId == f.Water.Id).Planned.Skip(5).ShouldAllBe(a => a == 250m);
        stored.Lines.Single(l => l.LineId == f.Water.Id).Planned.ShouldAllBe(a => a == 500m);
    }

    // ---- conflicts

    [Test]
    public void TwoWhoPaysChangesToOneLineInTheSameMonthsConflict()
    {
        Fixture f = NewFixture();
        Proposal other = f.Budget.CreateProposal("Ben pays").Value;
        f.Budget.StagePayersChange(f.Proposal.Id, f.Water.Id, 6, [new Payer(Anna, 50), new Payer(Ben, 50)], Members);
        f.Budget.StagePayersChange(other.Id, f.Water.Id, 8, [new Payer(Ben, 100)], Members);

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id, other.Id], May2027).Value;

        preview.Proposals[1].Conflict.ShouldNotBeNull().ShouldSatisfyAllConditions(
            c => c.ProposalId.ShouldBe(f.Proposal.Id),
            c => c.LineId.ShouldBe(f.Water.Id),
            c => c.Months.ShouldBe([8, 9, 10, 11, 12]));
        preview.Lines.ShouldHaveSingleItem().Payers[8].Payers.Count.ShouldBe(2);
    }

    [Test]
    public void AWhoPaysChangeAndAnAmountChangeToOneLineDoNotConflict()
    {
        Fixture f = NewFixture();
        Proposal other = f.Budget.CreateProposal("Cheaper water").Value;
        f.Budget.StagePayersChange(f.Proposal.Id, f.Water.Id, 6, [new Payer(Ben, 100)], Members);
        f.Budget.StageDatedChange(other.Id, f.Water.Id, 6, Rand(400));

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id, other.Id], May2027).Value;

        preview.Proposals.ShouldAllBe(p => !p.IsBlocked);
        PreviewedLine water = preview.Lines.ShouldHaveSingleItem();
        water.Months[5].Amount.Amount.ShouldBe(400m);
        water.Months[5].IsProposed.ShouldBeTrue();
        water.Months[4].IsProposed.ShouldBeFalse();
        water.Payers[5].Payers.ShouldBe([new Payer(Ben, 100)]);
    }

    [Test]
    public void WhoPaysChangesToDifferentLinesDoNotConflict()
    {
        Fixture f = NewFixture();
        Proposal other = f.Budget.CreateProposal("Rates too").Value;
        f.Budget.StagePayersChange(f.Proposal.Id, f.Water.Id, 6, [new Payer(Ben, 100)], Members);
        f.Budget.StagePayersChange(other.Id, f.Rates.Id, 6, [new Payer(Ben, 100)], Members);

        f.Budget.Preview([f.Proposal.Id, other.Id], May2027).Value.Proposals.ShouldAllBe(p => !p.IsBlocked);
    }

    // ---- commit

    [Test]
    public void CommittingAWhoPaysChangeSetsThePayersFromItsMonthAndLeavesTheAmounts()
    {
        Fixture f = NewFixture();
        f.Budget.StagePayersChange(f.Proposal.Id, f.Water.Id, 6, [new Payer(Anna, 50), new Payer(Ben, 50)], Members);
        f.Budget.ClearDomainEvents();

        Result<IReadOnlyList<CommittedLine>, BudgetError> result = f.Budget.CommitProposal(f.Proposal.Id, May2027);

        result.Value.ShouldHaveSingleItem().LineId.ShouldBe(f.Water.Id);
        f.Water.PayersFor(5, new Dictionary<TriggerId, int>()).ShouldBe([new Payer(Anna, 100)]);
        f.Water.PayersFor(6, new Dictionary<TriggerId, int>()).ShouldBe([new Payer(Anna, 50), new Payer(Ben, 50)]);
        f.Water.PayersFor(12, new Dictionary<TriggerId, int>()).ShouldBe([new Payer(Anna, 50), new Payer(Ben, 50)]);
        f.Water.PlannedAmounts.ShouldAllBe(p => p.Amount.Amount == 500m);
        f.Budget.Proposals.ShouldBeEmpty();
        f.Budget.DomainEvents.OfType<LinePayersChangedEvent>().ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            e => e.LineId.ShouldBe(f.Water.Id),
            e => e.FromMonth.ShouldBe(6));
    }

    [Test]
    public void AWhoPaysChangeStagedBeforeTheCurrentMonthStartsInItAtCommit()
    {
        Fixture f = NewFixture();
        f.Budget.StagePayersChange(f.Proposal.Id, f.Water.Id, 2, [new Payer(Ben, 100)], Members);

        f.Budget.CommitProposal(f.Proposal.Id, May2027).IsSuccess.ShouldBeTrue();

        f.Water.PayersFor(4, new Dictionary<TriggerId, int>()).ShouldBe([new Payer(Anna, 100)]);
        f.Water.PayersFor(5, new Dictionary<TriggerId, int>()).ShouldBe([new Payer(Ben, 100)]);
    }

    [Test]
    public void CommittingWhoPaysAndAnAmountTogetherAppliesBoth()
    {
        Fixture f = NewFixture();
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(900));
        f.Budget.StagePayersChange(f.Proposal.Id, f.Water.Id, 6, [new Payer(Ben, 100)], Members);

        f.Budget.CommitProposal(f.Proposal.Id, May2027).IsSuccess.ShouldBeTrue();

        f.Water.PlannedAmounts.First(p => p.Month == 6).Amount.Amount.ShouldBe(900m);
        f.Water.PayersFor(6, new Dictionary<TriggerId, int>()).ShouldBe([new Payer(Ben, 100)]);
    }

    [Test]
    public void AYearWhoseMonthsAreAllFrozenRefusesAWhoPaysCommitAndChangesNothing()
    {
        Fixture f = NewFixture();
        f.Budget.StagePayersChange(f.Proposal.Id, f.Water.Id, 6, [new Payer(Ben, 100)], Members);

        f.Budget.CommitProposal(f.Proposal.Id, new DateOnly(2028, 1, 1)).Error.ShouldBeOfType<ProposalYearFrozenError>();

        f.Water.PayerChanges.ShouldBeEmpty();
        f.Budget.Proposals.ShouldHaveSingleItem();
    }

    // ---- year copy

    [Test]
    public void YearCopyCarriesAWhoPaysChangeToNextYearsLine()
    {
        Fixture f = NewFixture();
        f.Budget.StagePayersChange(f.Proposal.Id, f.Water.Id, 6, [new Payer(Anna, 50), new Payer(Ben, 50)], Members);

        BudgetAggregate next = f.Budget.CopyToNextYear(null, May2027).Value;

        ProposalChange carried = next.Proposals.ShouldHaveSingleItem().Changes.ShouldHaveSingleItem();
        carried.Kind.ShouldBe(ProposalChangeKind.PayersChange);
        carried.LineId.ShouldBe(next.Lines.Single(l => l.Name == "Water").Id);
        carried.Month.ShouldBe(6);
        carried.Payers.ShouldBe([new Payer(Anna, 50), new Payer(Ben, 50)]);
    }

    // ---- helpers

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static Fixture NewFixture()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        Line water = AddLine(budget, home, "Water");
        Line rates = AddLine(budget, home, "Rates");
        budget.Commit(1, [new LineAmount(water.Id, Rand(500)), new LineAmount(rates.Id, Rand(300))], new DateOnly(2027, 1, 1));
        Proposal proposal = budget.CreateProposal("Share the water").Value;
        budget.ClearDomainEvents();

        return new Fixture(budget, home, water, rates, proposal);
    }

    private static Line AddLine(BudgetAggregate budget, Category home, string name)
    {
        Line line = budget.AddLine(
            new NewLine(home.Id, name, LineDirection.Expense, LineType.Fixed, [new Payer(Anna, 100)], Beneficiary.Household),
            Members,
            Tags).Value;
        budget.ClearDomainEvents();
        return line;
    }

    private sealed record Fixture(BudgetAggregate Budget, Category Home, Line Water, Line Rates, Proposal Proposal);
}
