using CSharpFunctionalExtensions;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget.Entities;

/// <summary>
/// A yearly change and a seasonal variation staged into a proposal: staged, previewed, clashing, committed and carried
/// by year copy, with the current month pinned to May 2027.
/// </summary>
public sealed class BudgetYearlyAndSeasonalProposalTests
{
    private static readonly UserId Anna = UserId.NewId();
    private static readonly DateOnly May2027 = new(2027, 5, 1);
    private static readonly DateOnly August2027 = new(2027, 8, 1);

    private static IReadOnlySet<UserId> Members { get; } = new HashSet<UserId> { Anna };

    private static IReadOnlySet<BeneficiaryTagId> Tags { get; } = new HashSet<BeneficiaryTagId>();

    // ---- staging

    [Test]
    public void AYearlyChangeIsStagedAndAnotherIsAddedBesideIt()
    {
        Fixture f = NewFixture();

        f.Budget.StageYearlyChange(f.Proposal.Id, f.Water.Id, 7, 10m, null, May2027).IsSuccess.ShouldBeTrue();
        f.Budget.StageYearlyChange(f.Proposal.Id, f.Water.Id, 7, null, Rand(-50), May2027).IsSuccess.ShouldBeTrue();

        f.Proposal.Changes.Select(c => (c.Kind, c.LineId, c.Month, c.Percent, c.Amount?.Amount, c.Months)).ShouldBe(
        [
            (ProposalChangeKind.YearlyChange, f.Water.Id, 7, 10m, null, null),
            (ProposalChangeKind.YearlyChange, f.Water.Id, 7, null, -50m, null)
        ]);
        f.Water.YearlyChanges.ShouldBeEmpty();
        StoredOf(f.Water).ShouldAllBe(a => a == 500m);
    }

    [Test]
    public void ASeasonalVariationIsStagedWithItsMonthsInOrder()
    {
        Fixture f = NewFixture();

        ProposalChange staged = f.Budget.StageSeasonalVariation(f.Proposal.Id, f.Water.Id, [8, 2, 6], 20m, null, May2027).Value;

        staged.Kind.ShouldBe(ProposalChangeKind.SeasonalVariation);
        staged.Months.ShouldBe([2, 6, 8]);
        staged.Month.ShouldBeNull();
        staged.Percent.ShouldBe(20m);
        f.Water.SeasonalVariations.ShouldBeEmpty();
    }

    [Test]
    public void AYearlyChangeIsRefusedForTheReasonsThePlansOwnIs()
    {
        Fixture f = NewFixture();
        LineId gym = StageGym(f);

        Result<ProposalChange, BudgetError> Stage(LineId line, int month, decimal? percent, decimal? amount) =>
            f.Budget.StageYearlyChange(f.Proposal.Id, line, month, percent, amount is { } a ? Rand(a) : null, May2027);

        f.Budget.StageYearlyChange(ProposalId.NewId(), f.Water.Id, 7, 10m, null, May2027).Error.ShouldBeOfType<ProposalNotFoundError>();
        foreach (LineId line in new[] { f.Water.Id, gym })
        {
            Stage(line, 13, 10m, null).Error.ShouldBeOfType<InvalidMonthError>();
            Stage(line, 4, 10m, null).Error.ShouldBeOfType<YearlyChangeMonthFrozenError>();
            Stage(line, 7, null, null).Error.ShouldBeOfType<InvalidYearlyChangeError>();
            Stage(line, 7, 10m, 50m).Error.ShouldBeOfType<InvalidYearlyChangeError>();
            Stage(line, 7, -101m, null).Error.ShouldBeOfType<InvalidYearlyChangeError>();
        }

        Stage(LineId.NewId(), 7, 10m, null).Error.ShouldBeOfType<LineNotFoundError>();
        Stage(f.Tithe.Id, 7, 10m, null).Error.ShouldBeOfType<LineIsCalculatedError>();
        f.Proposal.Changes.ShouldHaveSingleItem().Kind.ShouldBe(ProposalChangeKind.NewLine);
    }

    [Test]
    public void ASeasonalVariationIsRefusedForTheReasonsThePlansOwnIs()
    {
        Fixture f = NewFixture();
        LineId gym = StageGym(f);
        LineId party = StageNew(f, "Party", LineType.Event);

        Result<ProposalChange, BudgetError> Stage(LineId line, int[] months, decimal? percent, decimal? amount) =>
            f.Budget.StageSeasonalVariation(f.Proposal.Id, line, months, percent, amount is { } a ? Rand(a) : null, May2027);

        f.Budget.StageSeasonalVariation(ProposalId.NewId(), f.Water.Id, [6], 10m, null, May2027).Error.ShouldBeOfType<ProposalNotFoundError>();
        foreach (LineId line in new[] { f.Water.Id, gym })
        {
            Stage(line, [6, 13], 10m, null).Error.ShouldBeOfType<InvalidMonthError>();
            Stage(line, [], 10m, null).Error.ShouldBeOfType<InvalidSeasonalVariationError>();
            Stage(line, [6, 6], 10m, null).Error.ShouldBeOfType<InvalidSeasonalVariationError>();
            Stage(line, [6], null, null).Error.ShouldBeOfType<InvalidSeasonalVariationError>();
            Stage(line, [6], 10m, 50m).Error.ShouldBeOfType<InvalidSeasonalVariationError>();
            Stage(line, [6], -101m, null).Error.ShouldBeOfType<InvalidSeasonalVariationError>();
            Stage(line, [1, 4], 10m, null).Error.ShouldBeOfType<SeasonalVariationMonthsFrozenError>();
        }

        Stage(LineId.NewId(), [6], 10m, null).Error.ShouldBeOfType<LineNotFoundError>();
        Stage(f.Tithe.Id, [6], 10m, null).Error.ShouldBeOfType<LineIsCalculatedError>();
        Stage(f.Service.Id, [6], 10m, null).Error.ShouldBeOfType<InvalidSeasonalVariationError>();
        Stage(party, [6], 10m, null).Error.ShouldBeOfType<InvalidSeasonalVariationError>();
        f.Proposal.Changes.Count.ShouldBe(2);
    }

    // ---- preview

    [Test]
    public void ThePreviewEqualsThePlanWithTheSameChangesMadeDirectly()
    {
        Fixture staged = Layered();
        Fixture direct = Layered();
        staged.Budget.StageYearlyChange(staged.Proposal.Id, staged.Water.Id, 9, null, Rand(100), May2027);
        staged.Budget.StageSeasonalVariation(staged.Proposal.Id, staged.Water.Id, [2, 7, 10], -50m, null, May2027);
        direct.Budget.AddYearlyChange(direct.Water.Id, 9, null, Rand(100), May2027);
        direct.Budget.AddSeasonalVariation(direct.Water.Id, [2, 7, 10], -50m, null, May2027);

        PlanPreview preview = staged.Budget.Preview([staged.Proposal.Id], May2027).Value;

        PreviewedLine water = preview.Lines.Single(l => l.Name == "Water");
        AmountsOf(water).ShouldBe(StoredOf(direct.Water));
        AmountsOf(preview.Lines.Single(l => l.Name == "Tithe")).ShouldBe(StoredOf(direct.Tithe));
        water.Months[9].ShouldSatisfyAllConditions(
            m => m.Amount.ShouldBe(Rand(1)),
            m => m.CalculatedAmount.ShouldBe(direct.Water.PlannedAmounts.Single(p => p.Month == 10).CalculatedAmount),
            m => m.Layers.ShouldBe([PlanLayer.Baseline, PlanLayer.YearlyChange, PlanLayer.SeasonalVariation, PlanLayer.Override]));
        water.Months[1].IsProposed.ShouldBeFalse();
        water.Months[1].Layers.ShouldNotContain(PlanLayer.SeasonalVariation);
        water.Months.Where(m => m.IsProposed).Select(m => m.Month).ShouldBe([7, 9, 10, 11, 12]);

        // Water rises by 10% from June and by R20 in July, and is overridden in October
        static Fixture Layered()
        {
            Fixture f = NewFixture();
            f.Budget.AddYearlyChange(f.Water.Id, 6, 10m, null, May2027).IsSuccess.ShouldBeTrue();
            f.Budget.AddSeasonalVariation(f.Water.Id, [7], null, Rand(20), May2027).IsSuccess.ShouldBeTrue();
            f.Budget.Override(f.Water.Id, 10, Rand(1), May2027).IsSuccess.ShouldBeTrue();
            return f;
        }
    }

    [Test]
    public void ANewLineTakesBothAndCommitsAsPreviewed()
    {
        Fixture f = NewFixture();
        LineId gym = StageGym(f);
        f.Budget.StageDatedChange(f.Proposal.Id, gym, 5, Rand(400));
        f.Budget.StageYearlyChange(f.Proposal.Id, gym, 9, 10m, null, May2027);
        f.Budget.StageSeasonalVariation(f.Proposal.Id, gym, [6, 12], null, Rand(-100), May2027);

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id], May2027).Value;

        PreviewedLine line = preview.Lines.ShouldHaveSingleItem();
        AmountsOf(line).ShouldBe([0m, 0m, 0m, 0m, 400m, 300m, 400m, 400m, 440m, 440m, 440m, 340m]);
        line.Months[11].Layers.ShouldBe([PlanLayer.Baseline, PlanLayer.YearlyChange, PlanLayer.SeasonalVariation]);
        ItShouldCommitWhatThePreviewShowed(f, preview, May2027);
    }

    // ---- conflicts

    [Test]
    public void ASeasonalVariationClashesOnlyInItsOwnMonths()
    {
        Fixture f = NewFixture();
        Proposal june = f.Budget.CreateProposal("June").Value;
        Proposal august = f.Budget.CreateProposal("August").Value;
        f.Budget.StageSeasonalVariation(f.Proposal.Id, f.Water.Id, [3, 6, 7], 10m, null, May2027);
        f.Budget.StageOverride(june.Id, f.Water.Id, 6, Rand(1), May2027);
        f.Budget.StageOverride(august.Id, f.Water.Id, 8, Rand(1), May2027);

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id, june.Id, august.Id], May2027).Value;

        preview.Proposals[1].Conflict.ShouldNotBeNull().Months.ShouldBe([6]);
        preview.Proposals[2].IsBlocked.ShouldBeFalse();
    }

    [Test]
    public void AYearlyChangeClashesFromItsMonth()
    {
        Fixture f = NewFixture();
        Proposal june = f.Budget.CreateProposal("June").Value;
        Proposal later = f.Budget.CreateProposal("Later").Value;
        f.Budget.StageYearlyChange(f.Proposal.Id, f.Water.Id, 7, 10m, null, May2027);
        f.Budget.StageOverride(june.Id, f.Water.Id, 6, Rand(1), May2027);
        f.Budget.StageSeasonalVariation(later.Id, f.Water.Id, [6, 9, 11], 10m, null, May2027);

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id, june.Id, later.Id], May2027).Value;

        preview.Proposals[1].IsBlocked.ShouldBeFalse();
        preview.Proposals[2].Conflict.ShouldNotBeNull().Months.ShouldBe([9, 11]);
    }

    // ---- commit

    [Test]
    public void CommittingAfterMonthsHaveFrozenMatchesThePreview()
    {
        Fixture f = NewFixture();
        f.Budget.StageYearlyChange(f.Proposal.Id, f.Water.Id, 6, 10m, null, May2027);
        f.Budget.StageSeasonalVariation(f.Proposal.Id, f.Water.Id, [6, 9], null, Rand(30), May2027);
        f.Budget.StageSeasonalVariation(f.Proposal.Id, f.Water.Id, [5, 7], null, Rand(70), May2027);
        PlanPreview preview = f.Budget.Preview([f.Proposal.Id], August2027).Value;

        AmountsOf(preview.Lines.Single(l => l.Name == "Water"))
            .ShouldBe([500m, 500m, 500m, 500m, 500m, 500m, 500m, 550m, 580m, 550m, 550m, 550m]);
        ItShouldCommitWhatThePreviewShowed(f, preview, August2027);

        f.Water.YearlyChanges.ShouldHaveSingleItem().FromMonth.ShouldBe(8);
        // The whole pattern is kept for next year, and the one whose months have all frozen is left out
        f.Water.SeasonalVariations.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            v => v.Months.ShouldBe([6, 9]),
            v => v.AppliesFromMonth.ShouldBe(8));
    }

    [Test]
    public void VariationsThatDependOnTheirOrderCommitInTheOrderPreviewed()
    {
        Fixture f = NewFixture();
        for (int i = 0; i < 6; i++)
        {
            f.Budget.StageSeasonalVariation(f.Proposal.Id, f.Water.Id, [9], null, Rand(i % 2 == 0 ? -700 : 300 + i), May2027);
        }

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id], May2027).Value;

        ItShouldCommitWhatThePreviewShowed(f, preview, May2027);
    }

    [Test]
    public void ACommitIsRefusedWhenTheLineNowFollowsAPercentage()
    {
        Fixture yearly = NewFixture();
        yearly.Budget.StageYearlyChange(yearly.Proposal.Id, yearly.Rates.Id, 7, 10m, null, May2027);
        Fixture seasonal = NewFixture();
        seasonal.Budget.StageSeasonalVariation(seasonal.Proposal.Id, seasonal.Rates.Id, [7], 10m, null, May2027);

        foreach (Fixture f in new[] { yearly, seasonal })
        {
            f.Budget.SetPercentage(f.Rates.Id, TenPercentOf(f.Water), May2027).IsSuccess.ShouldBeTrue();

            f.Budget.CommitProposal(f.Proposal.Id, May2027).Error.ShouldBeOfType<LineIsCalculatedError>();

            f.Budget.Proposals.ShouldContain(f.Proposal);
            f.Rates.YearlyChanges.ShouldBeEmpty();
            f.Rates.SeasonalVariations.ShouldBeEmpty();
        }
    }

    [Test]
    public void ACommitIsRefusedWhenASeasonalVariationsLineIsNowAnEventLine()
    {
        Fixture f = NewFixture();
        f.Budget.StageSeasonalVariation(f.Proposal.Id, f.Rates.Id, [7], 10m, null, May2027);
        f.Budget.EditLine(f.Rates.Id, new LineChanges(LineType: LineType.Event), Members, Tags).IsSuccess.ShouldBeTrue();

        f.Budget.CommitProposal(f.Proposal.Id, May2027).Error.ShouldBeOfType<InvalidProposalChangeError>();

        f.Budget.Proposals.ShouldContain(f.Proposal);
    }

    // ---- year copy

    [Test]
    public void YearCopyCarriesBothToNextYearsLine()
    {
        Fixture f = NewFixture();
        f.Budget.StageYearlyChange(f.Proposal.Id, f.Water.Id, 7, 10m, null, May2027);
        f.Budget.StageSeasonalVariation(f.Proposal.Id, f.Water.Id, [6, 8], null, Rand(40), May2027);

        BudgetAggregate next = f.Budget.CopyToNextYear(null, May2027).Value;

        LineId water = next.Lines.Single(l => l.Name == "Water").Id;
        IReadOnlyList<ProposalChange> carried = next.Proposals.ShouldHaveSingleItem().Changes;
        carried.ShouldAllBe(c => c.LineId == water);
        carried[0].ShouldSatisfyAllConditions(
            c => c.Kind.ShouldBe(ProposalChangeKind.YearlyChange),
            c => c.Month.ShouldBe(7),
            c => c.Percent.ShouldBe(10m));
        carried[1].ShouldSatisfyAllConditions(
            c => c.Kind.ShouldBe(ProposalChangeKind.SeasonalVariation),
            c => c.Months.ShouldBe([6, 8]),
            c => c.Amount.ShouldBe(Rand(40)));
    }

    // ---- helpers

    // Commits the proposal the preview was made of, and compares every previewed line with what the plan then holds
    private static void ItShouldCommitWhatThePreviewShowed(Fixture f, PlanPreview preview, DateOnly currentMonth)
    {
        f.Budget.CommitProposal(f.Proposal.Id, currentMonth).IsSuccess.ShouldBeTrue();

        foreach (PreviewedLine previewed in preview.Lines)
        {
            StoredOf(f.Budget.Lines.Single(l => l.Name == previewed.Name)).ShouldBe(AmountsOf(previewed), previewed.Name);
        }
    }

    private static decimal[] AmountsOf(PreviewedLine line) => [.. line.Months.Select(m => m.Amount.Amount)];

    private static decimal[] StoredOf(Line line) =>
        [.. Enumerable.Range(1, 12).Select(month => line.PlannedAmounts.FirstOrDefault(p => p.Month == month)?.Amount.Amount ?? 0m)];

    private static Percentage TenPercentOf(Line line) => Percentage.Create(10m, PercentageBase.OfLine(line.Id)).Value;

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static LineId StageGym(Fixture f) => StageNew(f, "Gym", LineType.Fixed);

    private static LineId StageNew(Fixture f, string name, LineType type) => f.Budget.StageNewLine(
        f.Proposal.Id,
        new NewLine(f.Home.Id, name, LineDirection.Expense, type, [new Payer(Anna, 100)], Beneficiary.Household),
        Members,
        Tags).Value.NewLineId!.Value;

    // Water plans R500 and Rates R300 all year, Tithe 10% of Water from May, and Service is an event line
    private static Fixture NewFixture()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        Line water = AddLine(budget, home, "Water");
        Line rates = AddLine(budget, home, "Rates");
        Line tithe = AddLine(budget, home, "Tithe");
        Line service = AddLine(budget, home, "Service", LineType.Event);
        budget.Commit(1, [new LineAmount(water.Id, Rand(500)), new LineAmount(rates.Id, Rand(300))], new DateOnly(2027, 1, 1));
        budget.SetPercentage(tithe.Id, TenPercentOf(water), May2027).IsSuccess.ShouldBeTrue();
        Proposal proposal = budget.CreateProposal("Next increase").Value;

        return new Fixture(budget, home, water, rates, tithe, service, proposal);
    }

    private static Line AddLine(BudgetAggregate budget, Category home, string name, LineType type = LineType.Fixed) => budget.AddLine(
        new NewLine(home.Id, name, LineDirection.Expense, type, [new Payer(Anna, 100)], Beneficiary.Household),
        Members,
        Tags).Value;

    private sealed record Fixture(
        BudgetAggregate Budget,
        Category Home,
        Line Water,
        Line Rates,
        Line Tithe,
        Line Service,
        Proposal Proposal);
}
