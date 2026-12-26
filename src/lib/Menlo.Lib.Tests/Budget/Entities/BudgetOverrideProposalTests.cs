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
/// An override of one month staged into a proposal: staged, previewed, clashing, committed and left behind by year
/// copy, on a line of the plan, a new line and a percentage line, with the current month pinned to May 2027.
/// </summary>
public sealed class BudgetOverrideProposalTests
{
    private static readonly UserId Anna = UserId.NewId();
    private static readonly UserId Ben = UserId.NewId();
    private static readonly DateOnly May2027 = new(2027, 5, 1);
    private static readonly DateOnly July2027 = new(2027, 7, 1);
    private static readonly IReadOnlyDictionary<TriggerId, int> NoTriggers = new Dictionary<TriggerId, int>();

    private static IReadOnlySet<UserId> Members { get; } = new HashSet<UserId> { Anna, Ben };

    private static IReadOnlySet<BeneficiaryTagId> Tags { get; } = new HashSet<BeneficiaryTagId>();

    // ---- percentage lines

    [Test]
    public void AWhoPaysChangeToAPercentageLinePreviewsItsWorkedOutAmounts()
    {
        Fixture f = NewFixture();
        f.Budget.StagePayersChange(f.Proposal.Id, f.Tithe.Id, 6, [new Payer(Ben, 100)], Members);

        PreviewedLine tithe = f.Budget.Preview([f.Proposal.Id], May2027).Value.Lines.ShouldHaveSingleItem();

        AmountsOf(tithe).ShouldBe(StoredOf(f.Tithe));
        tithe.Months.ShouldAllBe(m => !m.IsProposed);
        tithe.Months[5].Layers.ShouldBe([PlanLayer.Percentage]);
        tithe.Payers[5].Payers.ShouldBe([new Payer(Ben, 100)]);
    }

    [Test]
    public void AnOverrideOfAPercentageLineKeepsTheWorkedOutAmountBeneathAndItsFollowersFollow()
    {
        Fixture f = NewFixture();
        Line follower = AddLine(f.Budget, f.Home, "Follower");
        f.Budget.SetPercentage(follower.Id, HalfOf(f.Tithe), May2027).IsSuccess.ShouldBeTrue();
        f.Budget.StageOverride(f.Proposal.Id, f.Tithe.Id, 8, Rand(200), May2027);

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id], May2027).Value;

        PreviewedLine tithe = preview.Lines.Single(l => l.Id == f.Tithe.Id);
        tithe.Months[7].ShouldSatisfyAllConditions(
            m => m.Amount.Amount.ShouldBe(200m),
            m => m.StoredAmount.Amount.ShouldBe(50m),
            m => m.CalculatedAmount!.Value.Amount.ShouldBe(50m),
            m => m.Layers.ShouldBe([PlanLayer.Percentage, PlanLayer.Override]),
            m => m.IsProposed.ShouldBeTrue());
        tithe.Months.Where(m => m.Month is >= 5 and not 8).ShouldAllBe(m => m.Amount.Amount == 50m && !m.IsProposed);
        PreviewedLine followed = preview.Lines.Single(l => l.Id == follower.Id);
        followed.Months[7].Amount.Amount.ShouldBe(100m);
        followed.Months[6].Amount.Amount.ShouldBe(25m);
    }

    [Test]
    public void APercentageLineChangedInTheSameProposalAsItsBaseFollowsThePreviewedBase()
    {
        Fixture f = NewFixture();
        f.Budget.StagePayersChange(f.Proposal.Id, f.Tithe.Id, 6, [new Payer(Ben, 100)], Members);
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 9, Rand(900));

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id], May2027).Value;

        PreviewedLine tithe = preview.Lines.Single(l => l.Id == f.Tithe.Id);
        tithe.Months.Where(m => m.Month is >= 5 and < 9).ShouldAllBe(m => m.Amount.Amount == 50m && !m.IsProposed);
        tithe.Months.Where(m => m.Month >= 9).ShouldAllBe(m => m.Amount.Amount == 90m && m.IsProposed);
        ItShouldCommitWhatThePreviewShowed(f, preview, May2027);
    }

    // ---- staging

    [Test]
    public void AnOverrideIsStagedIntoTheProposalAndLeavesTheLineAlone()
    {
        Fixture f = NewFixture();

        ProposalChange staged = f.Budget.StageOverride(f.Proposal.Id, f.Water.Id, 8, Rand(900), May2027).Value;

        f.Proposal.Changes.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            c => c.Id.ShouldBe(staged.Id),
            c => c.Kind.ShouldBe(ProposalChangeKind.Override),
            c => c.LineId.ShouldBe(f.Water.Id),
            c => c.Month.ShouldBe(8),
            c => c.Amount.ShouldBe(Rand(900)));
        f.Water.Overrides.ShouldBeEmpty();
        StoredOf(f.Water).ShouldAllBe(a => a == 500m);
        f.Budget.DomainEvents.OfType<ProposalChangeStagedEvent>().ShouldHaveSingleItem().ProposalChangeId.ShouldBe(staged.Id);
    }

    [Test]
    public void StagingTheSameLineAndMonthAgainReplacesTheAmount()
    {
        Fixture f = NewFixture();
        ProposalChange first = f.Budget.StageOverride(f.Proposal.Id, f.Water.Id, 8, Rand(900), May2027).Value;
        f.Budget.StageOverride(f.Proposal.Id, f.Water.Id, 9, Rand(100), May2027);

        ProposalChange again = f.Budget.StageOverride(f.Proposal.Id, f.Water.Id, 8, Rand(700), May2027).Value;

        again.Id.ShouldBe(first.Id);
        f.Proposal.Changes.Select(c => (c.Month, c.Amount!.Value.Amount)).ShouldBe([(8, 700m), (9, 100m)]);
    }

    [Test]
    public void AnOverrideIsRefusedForTheReasonsThePlansOwnIs()
    {
        Fixture f = NewFixture();

        f.Budget.StageOverride(ProposalId.NewId(), f.Water.Id, 8, Rand(1), May2027).Error.ShouldBeOfType<ProposalNotFoundError>();
        f.Budget.StageOverride(f.Proposal.Id, f.Water.Id, 0, Rand(1), May2027).Error.ShouldBeOfType<InvalidMonthError>();
        f.Budget.StageOverride(f.Proposal.Id, f.Water.Id, 13, Rand(1), May2027).Error.ShouldBeOfType<InvalidMonthError>();
        f.Budget.StageOverride(f.Proposal.Id, f.Water.Id, 4, Rand(1), May2027).Error.ShouldBeOfType<OverrideMonthFrozenError>();
        f.Budget.StageOverride(f.Proposal.Id, f.Water.Id, 8, Rand(-1), May2027).Error.ShouldBeOfType<InvalidOverrideError>();
        f.Budget.StageOverride(f.Proposal.Id, LineId.NewId(), 8, Rand(1), May2027).Error.ShouldBeOfType<LineNotFoundError>();
        f.Proposal.Changes.ShouldBeEmpty();
    }

    [Test]
    public void AnOverrideOfANewLineIsStagedReplacedAndRefusedAsForALineOfThePlan()
    {
        Fixture f = NewFixture();
        LineId gym = StageGym(f);

        f.Budget.StageOverride(f.Proposal.Id, gym, 8, Rand(900), May2027).IsSuccess.ShouldBeTrue();
        f.Budget.StageOverride(f.Proposal.Id, gym, 8, Rand(700), May2027).IsSuccess.ShouldBeTrue();

        f.Budget.StageOverride(f.Proposal.Id, gym, 4, Rand(1), May2027).Error.ShouldBeOfType<OverrideMonthFrozenError>();
        f.Budget.StageOverride(f.Proposal.Id, gym, 8, Rand(-1), May2027).Error.ShouldBeOfType<InvalidOverrideError>();
        Proposal other = f.Budget.CreateProposal("Other").Value;
        f.Budget.StageOverride(other.Id, gym, 8, Rand(1), May2027).Error.ShouldBeOfType<LineNotFoundError>();
        f.Proposal.Changes.Single(c => c.Kind == ProposalChangeKind.Override).Amount.ShouldBe(Rand(700));
    }

    // ---- preview

    [Test]
    public void APreviewChangesOnlyTheOverriddenMonthAndKeepsTheAmountBeneath()
    {
        Fixture f = NewFixture();
        f.Budget.StageOverride(f.Proposal.Id, f.Rates.Id, 8, Rand(900), May2027);

        PreviewedLine rates = f.Budget.Preview([f.Proposal.Id], May2027).Value.Lines.ShouldHaveSingleItem();

        rates.Months[7].ShouldSatisfyAllConditions(
            m => m.Amount.Amount.ShouldBe(900m),
            m => m.StoredAmount.Amount.ShouldBe(300m),
            m => m.CalculatedAmount!.Value.Amount.ShouldBe(300m),
            m => m.Layers.ShouldBe([PlanLayer.Baseline, PlanLayer.Override]),
            m => m.IsProposed.ShouldBeTrue());
        rates.Months.Where(m => m.Month != 8).ShouldAllBe(m => m.Amount.Amount == 300m && !m.IsProposed && m.CalculatedAmount == null);
        StoredOf(f.Rates).ShouldAllBe(a => a == 300m);
    }

    [Test]
    public void AStagedOverrideWinsOverAStoredOneAndOverTheProposalsOwnAmountFromAMonth()
    {
        Fixture f = NewFixture();
        f.Budget.Override(f.Rates.Id, 8, Rand(1000), May2027);
        f.Budget.StageOverride(f.Proposal.Id, f.Rates.Id, 8, Rand(900), May2027);
        f.Budget.StageDatedChange(f.Proposal.Id, f.Rates.Id, 7, Rand(400));

        PreviewedLine rates = f.Budget.Preview([f.Proposal.Id], May2027).Value.Lines.ShouldHaveSingleItem();

        rates.Months[7].Amount.Amount.ShouldBe(900m);
        rates.Months[7].StoredAmount.Amount.ShouldBe(1000m);
        rates.Months[7].CalculatedAmount!.Value.Amount.ShouldBe(400m);
        rates.Months[8].Amount.Amount.ShouldBe(400m);
    }

    [Test]
    public void AnOverrideWhoseMonthHasSinceFrozenIsLeftOutOfThePreview()
    {
        Fixture f = NewFixture();
        f.Budget.StageOverride(f.Proposal.Id, f.Rates.Id, 6, Rand(900), May2027);

        PreviewedLine rates = f.Budget.Preview([f.Proposal.Id], July2027).Value.Lines.ShouldHaveSingleItem();

        rates.Months.ShouldAllBe(m => m.Amount.Amount == 300m && !m.IsProposed);
    }

    [Test]
    public void ANewIncomeLineWithAOneMonthAmountAndANewSplitPreviewsBoth()
    {
        Fixture f = NewFixture();
        LineId bonus = f.Budget.StageNewLine(
            f.Proposal.Id,
            new NewLine(f.Home.Id, "Side job", LineDirection.Income, LineType.Fixed, [new Payer(Anna, 100)], Beneficiary.Household),
            Members,
            Tags).Value.NewLineId!.Value;
        f.Budget.StageDatedChange(f.Proposal.Id, bonus, 6, Rand(2000));
        f.Budget.StageOverride(f.Proposal.Id, bonus, 12, Rand(5000), May2027);
        f.Budget.StagePayersChange(f.Proposal.Id, bonus, 9, [new Payer(Ben, 100)], Members).IsSuccess.ShouldBeTrue();

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id], May2027).Value;

        PreviewedLine line = preview.Lines.ShouldHaveSingleItem();
        AmountsOf(line).ShouldBe([0m, 0m, 0m, 0m, 0m, 2000m, 2000m, 2000m, 2000m, 2000m, 2000m, 5000m]);
        line.Months[11].CalculatedAmount!.Value.Amount.ShouldBe(2000m);
        line.Months[11].Layers.ShouldBe([PlanLayer.Baseline, PlanLayer.Override]);
        line.Payers.Where(p => p.Month < 9).ShouldAllBe(p => p.Payers[0].UserId == Anna);
        line.Payers.Where(p => p.Month >= 9).ShouldAllBe(p => p.Payers[0].UserId == Ben);
        ItShouldCommitWhatThePreviewShowed(f, preview, May2027);
    }

    // ---- conflicts

    [Test]
    public void OverridesInDifferentMonthsOfOneLineDoNotClash()
    {
        Fixture f = NewFixture();
        Proposal other = f.Budget.CreateProposal("Holiday").Value;
        DateOnly january = new(2027, 1, 1);
        f.Budget.StageOverride(f.Proposal.Id, f.Rates.Id, 3, Rand(900), january);
        f.Budget.StageOverride(other.Id, f.Rates.Id, 8, Rand(800), january);

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id, other.Id], january).Value;

        preview.Proposals.ShouldAllBe(p => !p.IsBlocked);
        PreviewedLine rates = preview.Lines.ShouldHaveSingleItem();
        rates.Months[2].Amount.Amount.ShouldBe(900m);
        rates.Months[7].Amount.Amount.ShouldBe(800m);
    }

    [Test]
    public void AnOverrideInAugustClashesWithADatedChangeFromMarchInAugustAlone()
    {
        Fixture f = NewFixture();
        Proposal other = f.Budget.CreateProposal("Higher rates").Value;
        DateOnly january = new(2027, 1, 1);
        f.Budget.StageOverride(f.Proposal.Id, f.Rates.Id, 8, Rand(900), january);
        f.Budget.StageDatedChange(other.Id, f.Rates.Id, 3, Rand(400));

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id, other.Id], january).Value;

        preview.Proposals[1].Conflict.ShouldNotBeNull().Months.ShouldBe([8]);
    }

    // ---- commit

    [Test]
    public void CommittingSetsTheOverrideOnALineOfThePlanAndOnAPercentageLine()
    {
        Fixture f = NewFixture();
        f.Budget.StageOverride(f.Proposal.Id, f.Rates.Id, 8, Rand(900), May2027);
        f.Budget.StageOverride(f.Proposal.Id, f.Tithe.Id, 9, Rand(200), May2027);
        f.Budget.StagePayersChange(f.Proposal.Id, f.Tithe.Id, 6, [new Payer(Ben, 100)], Members);
        PlanPreview preview = f.Budget.Preview([f.Proposal.Id], May2027).Value;

        ItShouldCommitWhatThePreviewShowed(f, preview, May2027);

        f.Rates.Overrides.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            o => o.Month.ShouldBe(8),
            o => o.Amount.ShouldBe(Rand(900)));
        f.Rates.PlannedAmounts.Single(p => p.Month == 8).CalculatedAmount.ShouldBe(Rand(300));
        f.Tithe.PlannedAmounts.Single(p => p.Month == 9).CalculatedAmount.ShouldBe(Rand(50));
    }

    [Test]
    public void CommittingLeavesOutAnOverrideWhoseMonthHasSinceFrozen()
    {
        Fixture f = NewFixture();
        f.Budget.StageOverride(f.Proposal.Id, f.Rates.Id, 6, Rand(900), May2027);
        f.Budget.StageOverride(f.Proposal.Id, f.Rates.Id, 8, Rand(800), May2027);
        PlanPreview preview = f.Budget.Preview([f.Proposal.Id], July2027).Value;

        ItShouldCommitWhatThePreviewShowed(f, preview, July2027);

        f.Rates.Overrides.ShouldHaveSingleItem().Month.ShouldBe(8);
    }

    [Test]
    public void TwoSplitsOfANewLineStagedBeforeTheCurrentMonthCommitAsPreviewed()
    {
        Fixture f = NewFixture();
        LineId gym = StageGym(f);
        f.Budget.StagePayersChange(f.Proposal.Id, gym, 3, [new Payer(Ben, 100)], Members);
        f.Budget.StagePayersChange(f.Proposal.Id, gym, 2, [new Payer(Anna, 50), new Payer(Ben, 50)], Members);

        PreviewedLine previewed = f.Budget.Preview([f.Proposal.Id], May2027).Value.Lines.ShouldHaveSingleItem();
        f.Budget.CommitProposal(f.Proposal.Id, May2027).IsSuccess.ShouldBeTrue();

        previewed.Payers[4].Payers.ShouldBe([new Payer(Ben, 100)]);
        f.Budget.Lines.Single(l => l.Name == "Gym").PayersFor(5, NoTriggers).ShouldBe(previewed.Payers[4].Payers);
    }

    // ---- year copy

    [Test]
    public void YearCopyLeavesAStagedOverrideBehindAndCarriesTheRest()
    {
        Fixture f = NewFixture();
        f.Budget.StageOverride(f.Proposal.Id, f.Rates.Id, 8, Rand(900), May2027);
        f.Budget.StageDatedChange(f.Proposal.Id, f.Rates.Id, 9, Rand(400));

        BudgetAggregate next = f.Budget.CopyToNextYear(null, May2027).Value;

        next.Proposals.ShouldHaveSingleItem().Changes.ShouldHaveSingleItem().Kind.ShouldBe(ProposalChangeKind.DatedChange);
    }

    [Test]
    public void YearCopyCarriesAProposalThatHeldOnlyOverridesWithoutThem()
    {
        Fixture f = NewFixture();
        f.Budget.StageOverride(f.Proposal.Id, f.Rates.Id, 8, Rand(900), May2027);

        BudgetAggregate next = f.Budget.CopyToNextYear(null, May2027).Value;

        next.Proposals.ShouldHaveSingleItem().Changes.ShouldBeEmpty();
    }

    // ---- helpers

    // Commits the proposal the preview was made of, and compares every previewed line with what the plan then holds
    private static void ItShouldCommitWhatThePreviewShowed(Fixture f, PlanPreview preview, DateOnly currentMonth)
    {
        f.Budget.CommitProposal(f.Proposal.Id, currentMonth).IsSuccess.ShouldBeTrue();

        foreach (PreviewedLine previewed in preview.Lines)
        {
            Line line = f.Budget.Lines.Single(l => l.Name == previewed.Name);
            StoredOf(line).ShouldBe(AmountsOf(previewed), previewed.Name);
            foreach (ProposedPayers split in previewed.Payers)
            {
                line.PayersFor(split.Month, NoTriggers).ShouldBe(split.Payers);
            }
        }
    }

    private static decimal[] AmountsOf(PreviewedLine line) => [.. line.Months.Select(m => m.Amount.Amount)];

    private static decimal[] StoredOf(Line line) =>
        [.. Enumerable.Range(1, 12).Select(month => line.PlannedAmounts.FirstOrDefault(p => p.Month == month)?.Amount.Amount ?? 0m)];

    private static Percentage HalfOf(Line line) => Percentage.Create(50m, PercentageBase.OfLine(line.Id)).Value;

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static LineId StageGym(Fixture f) => f.Budget.StageNewLine(
        f.Proposal.Id,
        new NewLine(f.Home.Id, "Gym", LineDirection.Expense, LineType.Fixed, [new Payer(Anna, 100)], Beneficiary.Household),
        Members,
        Tags).Value.NewLineId!.Value;

    // Water plans R500 and Rates R300 all year, and Tithe 10% of Water from May
    private static Fixture NewFixture()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        Line tithe = AddLine(budget, home, "Tithe");
        Line water = AddLine(budget, home, "Water");
        Line rates = AddLine(budget, home, "Rates");
        budget.Commit(1, [new LineAmount(water.Id, Rand(500)), new LineAmount(rates.Id, Rand(300))], new DateOnly(2027, 1, 1));
        budget.SetPercentage(tithe.Id, Percentage.Create(10m, PercentageBase.OfLine(water.Id)).Value, May2027).IsSuccess.ShouldBeTrue();
        Proposal proposal = budget.CreateProposal("One-off costs").Value;
        budget.ClearDomainEvents();

        return new Fixture(budget, home, water, rates, tithe, proposal);
    }

    private static Line AddLine(BudgetAggregate budget, Category home, string name) => budget.AddLine(
        new NewLine(home.Id, name, LineDirection.Expense, LineType.Fixed, [new Payer(Anna, 100)], Beneficiary.Household),
        Members,
        Tags).Value;

    private sealed record Fixture(BudgetAggregate Budget, Category Home, Line Water, Line Rates, Line Tithe, Proposal Proposal);
}
