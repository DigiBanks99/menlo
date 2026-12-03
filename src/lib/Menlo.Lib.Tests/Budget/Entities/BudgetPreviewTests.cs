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
/// Previewing switched-on proposals over the stored plan, with the current month pinned to May 2027: open months only,
/// in memory, and a proposal that clashes with one switched on before it is blocked.
/// </summary>
public sealed class BudgetPreviewTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly DateOnly May2027 = new(2027, 5, 1);

    // ---- preview

    [Test]
    public void NoProposalSwitchedOnPreviewsNothing()
    {
        Fixture f = NewFixture();

        PlanPreview preview = f.Budget.Preview([], May2027).Value;

        preview.Proposals.ShouldBeEmpty();
        preview.Lines.ShouldBeEmpty();
    }

    [Test]
    public void AProposalTheBudgetDoesNotHaveIsNotFound()
    {
        Fixture f = NewFixture();
        ProposalId unknown = ProposalId.NewId();

        Result<PlanPreview, BudgetError> result = f.Budget.Preview([f.Proposal.Id, unknown], May2027);

        result.Error.ShouldBeOfType<ProposalNotFoundError>().ProposalId.ShouldBe(unknown);
    }

    [Test]
    public void ADatedChangeIsPreviewedFromItsMonthWithTheStoredAmountKept()
    {
        Fixture f = NewFixture();
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(900));

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id], May2027).Value;

        PreviewedLine water = preview.Lines.ShouldHaveSingleItem();
        ItShouldApplyTheProposal();
        ItShouldPlanTheNewAmountFromJune();
        ItShouldKeepWhatIsStoredBeside();
        ItShouldMarkTheMonthsItChanges();

        void ItShouldApplyTheProposal() => preview.Proposals.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            p => p.Id.ShouldBe(f.Proposal.Id),
            p => p.Name.ShouldBe("Move to the new school"),
            p => p.IsBlocked.ShouldBeFalse(),
            p => p.Conflict.ShouldBeNull());

        void ItShouldPlanTheNewAmountFromJune()
        {
            water.ShouldSatisfyAllConditions(
                l => l.Id.ShouldBe(f.Water.Id),
                l => l.IsNew.ShouldBeFalse(),
                l => l.ProposalId.ShouldBeNull(),
                l => l.Name.ShouldBe("Water"),
                l => l.CategoryId.ShouldBe(f.Home.Id));
            Amounts(water).ShouldBe([500m, 500m, 500m, 500m, 500m, 900m, 900m, 900m, 900m, 900m, 900m, 900m]);
            water.Months[5].Layers.ShouldBe([PlanLayer.Baseline]);
        }

        void ItShouldKeepWhatIsStoredBeside() => water.Months.ShouldAllBe(m => m.StoredAmount.Amount == 500m);

        void ItShouldMarkTheMonthsItChanges() =>
            water.Months.Where(m => m.IsProposed).Select(m => m.Month).ShouldBe([6, 7, 8, 9, 10, 11, 12]);
    }

    [Test]
    public void APreviewNeverChangesTheStoredPlan()
    {
        Fixture f = NewFixture();
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(900));
        f.Budget.StageConditionalChange(f.Proposal.Id, f.Rates.Id, f.School.Id, 10m, null);
        f.Budget.StageEventAmount(f.Proposal.Id, f.Service.Id, 9, Rand(2400), May2027);
        f.Budget.ClearDomainEvents();
        decimal[] water = Planned(f.Water);
        decimal[] rates = Planned(f.Rates);
        decimal[] service = Planned(f.Service);

        f.Budget.Preview([f.Proposal.Id], May2027).IsSuccess.ShouldBeTrue();

        Planned(f.Water).ShouldBe(water);
        Planned(f.Rates).ShouldBe(rates);
        Planned(f.Service).ShouldBe(service);
        f.Water.Changes.Select(c => (c.Month, c.Amount.Amount)).ShouldBe([(1, 500m)]);
        f.Rates.ConditionalChanges.ShouldBeEmpty();
        f.Service.EventAmounts.ShouldBeEmpty();
        f.Budget.Lines.Count.ShouldBe(3);
        f.Budget.DomainEvents.ShouldBeEmpty();
    }

    [Test]
    public void ADatedChangeStagedBeforeTheCurrentMonthStartsInItAndFrozenMonthsKeepWhatIsStored()
    {
        Fixture f = NewFixture();
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 2, Rand(800));

        PreviewedLine water = f.Budget.Preview([f.Proposal.Id], May2027).Value.Lines.ShouldHaveSingleItem();

        Amounts(water).ShouldBe([500m, 500m, 500m, 500m, 800m, 800m, 800m, 800m, 800m, 800m, 800m, 800m]);
        water.Months.Where(m => m.IsProposed).Select(m => m.Month).ShouldBe([5, 6, 7, 8, 9, 10, 11, 12]);
    }

    [Test]
    public void TwoDatedChangesStagedBeforeTheCurrentMonthLeaveTheLaterMonthsAmount()
    {
        Fixture f = NewFixture();
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 3, Rand(850));
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 2, Rand(800));

        PreviewedLine water = f.Budget.Preview([f.Proposal.Id], May2027).Value.Lines.ShouldHaveSingleItem();

        Amounts(water)[4..].ShouldAllBe(m => m == 850m);
    }

    [Test]
    public void ADatedChangeKeepsALaterStoredChangeInPlace()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(9, [new LineAmount(f.Water.Id, Rand(600))], May2027);
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(900));

        PreviewedLine water = f.Budget.Preview([f.Proposal.Id], May2027).Value.Lines.ShouldHaveSingleItem();

        Amounts(water).ShouldBe([500m, 500m, 500m, 500m, 500m, 900m, 900m, 900m, 600m, 600m, 600m, 600m]);
    }

    [Test]
    public void AnOverrideStaysOnTopOfAProposedChange()
    {
        Fixture f = NewFixture();
        f.Budget.Override(f.Water.Id, 7, Rand(700), May2027);
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(900));

        PreviewedMonth july = f.Budget.Preview([f.Proposal.Id], May2027).Value.Lines.ShouldHaveSingleItem().Months[6];

        july.ShouldSatisfyAllConditions(
            m => m.Amount.Amount.ShouldBe(700m),
            m => m.StoredAmount.Amount.ShouldBe(700m),
            m => m.CalculatedAmount!.Value.Amount.ShouldBe(900m),
            m => m.Layers.ShouldBe([PlanLayer.Baseline, PlanLayer.Override]),
            m => m.IsProposed.ShouldBeTrue());
    }

    [Test]
    public void AFrozenOverriddenMonthKeepsItsStoredCalculatedAmount()
    {
        Fixture f = NewFixture();
        f.Budget.Override(f.Water.Id, 5, Rand(650), May2027);
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(900));

        PreviewedMonth may = f.Budget.Preview([f.Proposal.Id], new DateOnly(2027, 6, 1)).Value
            .Lines.ShouldHaveSingleItem().Months[4];

        may.ShouldSatisfyAllConditions(
            m => m.Amount.Amount.ShouldBe(650m),
            m => m.CalculatedAmount!.Value.Amount.ShouldBe(500m),
            m => m.Layers.ShouldBe([PlanLayer.Baseline, PlanLayer.Override]),
            m => m.IsProposed.ShouldBeFalse());
    }

    [Test]
    public void AnEventAmountIsPreviewedInItsMonthOnly()
    {
        Fixture f = NewFixture();
        f.Budget.StageEventAmount(f.Proposal.Id, f.Service.Id, 9, Rand(2400), May2027);

        PreviewedLine service = f.Budget.Preview([f.Proposal.Id], May2027).Value.Lines.ShouldHaveSingleItem();

        Amounts(service).ShouldBe([0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 2400m, 0m, 0m, 0m]);
        service.Months[8].Layers.ShouldBe([PlanLayer.Event]);
        service.Months.Where(m => m.IsProposed).Select(m => m.Month).ShouldBe([9]);
    }

    [Test]
    public void AnEventAmountInAMonthThatHasSinceFrozenIsLeftOut()
    {
        Fixture f = NewFixture();
        f.Budget.StageEventAmount(f.Proposal.Id, f.Service.Id, 6, Rand(2400), May2027);

        PreviewedLine service = f.Budget.Preview([f.Proposal.Id], new DateOnly(2027, 7, 1)).Value.Lines.ShouldHaveSingleItem();

        Amounts(service).ShouldAllBe(m => m == 0m);
        service.Months.ShouldAllBe(m => !m.IsProposed);
    }

    [Test]
    public void AConditionalChangeIsPreviewedFromItsTriggersMonth()
    {
        Fixture f = NewFixture();
        f.Budget.StageConditionalChange(f.Proposal.Id, f.Water.Id, f.School.Id, 10m, null);

        PreviewedLine water = f.Budget.Preview([f.Proposal.Id], May2027).Value.Lines.ShouldHaveSingleItem();

        Amounts(water)[4..].ShouldBe([500m, 500m, 500m, 550m, 550m, 550m, 550m, 550m]);
        water.Months[7].Layers.ShouldBe([PlanLayer.Baseline, PlanLayer.ConditionalChange]);
        water.Months.Where(m => m.IsProposed).Select(m => m.Month).ShouldBe([8, 9, 10, 11, 12]);
    }

    [Test]
    public void ANewLineIsPreviewedInItsCategoryWithNothingStored()
    {
        Fixture f = NewFixture();
        ProposalChange gym = f.Budget.StageNewLine(f.Proposal.Id, NewLineIn(f, "Gym"), Members, Tags).Value;
        f.Budget.StageDatedChange(f.Proposal.Id, gym.NewLineId!.Value, 6, Rand(450));

        PreviewedLine line = f.Budget.Preview([f.Proposal.Id], May2027).Value.Lines.ShouldHaveSingleItem();

        line.ShouldSatisfyAllConditions(
            l => l.Id.ShouldBe(gym.NewLineId!.Value),
            l => l.IsNew.ShouldBeTrue(),
            l => l.ProposalId.ShouldBe(f.Proposal.Id),
            l => l.CategoryId.ShouldBe(f.Home.Id),
            l => l.Name.ShouldBe("Gym"),
            l => l.Direction.ShouldBe(LineDirection.Expense),
            l => l.LineType.ShouldBe(LineType.Fixed));
        Amounts(line).ShouldBe([0m, 0m, 0m, 0m, 0m, 450m, 450m, 450m, 450m, 450m, 450m, 450m]);
        line.Months.ShouldAllBe(m => m.StoredAmount.Amount == 0m);
        line.Months.Where(m => m.IsProposed).Select(m => m.Month).ShouldBe([5, 6, 7, 8, 9, 10, 11, 12]);
        line.Months[0].Layers.ShouldBeEmpty();
        line.Months[5].Layers.ShouldBe([PlanLayer.Baseline]);
        f.Budget.Lines.ShouldNotContain(l => l.Name == "Gym");
    }

    [Test]
    public void ANewEventLineIsPreviewedWithItsEventAmounts()
    {
        Fixture f = NewFixture();
        NewLine party = NewLineIn(f, "Party") with { LineType = LineType.Event };
        ProposalChange line = f.Budget.StageNewLine(f.Proposal.Id, party, Members, Tags).Value;
        f.Budget.StageEventAmount(f.Proposal.Id, line.NewLineId!.Value, 10, Rand(3000), May2027);

        PreviewedLine previewed = f.Budget.Preview([f.Proposal.Id], May2027).Value.Lines.ShouldHaveSingleItem();

        Amounts(previewed)[9].ShouldBe(3000m);
        Amounts(previewed).Sum().ShouldBe(3000m);
        previewed.Months[9].Layers.ShouldBe([PlanLayer.Event]);
    }

    [Test]
    public void ALineNoAppliedProposalChangesIsLeftOut()
    {
        Fixture f = NewFixture();
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(900));

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id], May2027).Value;

        preview.Lines.Select(l => l.Id).ShouldBe([f.Water.Id]);
    }

    [Test]
    public void ABudgetOfAnEarlierYearHasNothingToPreview()
    {
        Fixture f = NewFixture();
        Proposal other = f.Budget.CreateProposal("Lower water").Value;
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(900));
        f.Budget.StageDatedChange(other.Id, f.Water.Id, 9, Rand(400));

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id, other.Id], new DateOnly(2028, 3, 1)).Value;

        preview.Proposals.ShouldAllBe(p => !p.IsBlocked);
        PreviewedLine water = preview.Lines.ShouldHaveSingleItem();
        Amounts(water).ShouldAllBe(m => m == 500m);
        water.Months.ShouldAllBe(m => !m.IsProposed);
    }

    [Test]
    public void AProposalSwitchedOnTwiceCountsOnce()
    {
        Fixture f = NewFixture();
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(900));

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id, f.Proposal.Id], May2027).Value;

        preview.Proposals.ShouldHaveSingleItem().IsBlocked.ShouldBeFalse();
    }

    // ---- conflicts

    [Test]
    public void TheSecondProposalToChangeALineInTheSameMonthsIsBlockedNamingTheFirstAndTheLine()
    {
        Fixture f = NewFixture();
        Proposal lower = f.Budget.CreateProposal("Lower water").Value;
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(900));
        f.Budget.StageDatedChange(lower.Id, f.Water.Id, 9, Rand(400));

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id, lower.Id], May2027).Value;

        ItShouldApplyTheFirst();
        ItShouldBlockTheSecondNamingTheFirstAndTheLine();
        ItShouldLeaveTheBlockedChangesOut();

        void ItShouldApplyTheFirst() => preview.Proposals[0].IsBlocked.ShouldBeFalse();

        void ItShouldBlockTheSecondNamingTheFirstAndTheLine() =>
            preview.Proposals[1].ShouldSatisfyAllConditions(
                p => p.Id.ShouldBe(lower.Id),
                p => p.IsBlocked.ShouldBeTrue(),
                p => p.Conflict.ShouldBe(new ProposalConflict(f.Proposal.Id, "Move to the new school", f.Water.Id, "Water", [9, 10, 11, 12]),
                    new ConflictComparer()));

        void ItShouldLeaveTheBlockedChangesOut() =>
            Amounts(preview.Lines.ShouldHaveSingleItem())[8..].ShouldAllBe(m => m == 900m);
    }

    [Test]
    public void TheOrderTheyAreSwitchedOnDecidesWhichIsBlocked()
    {
        Fixture f = NewFixture();
        Proposal lower = f.Budget.CreateProposal("Lower water").Value;
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(900));
        f.Budget.StageDatedChange(lower.Id, f.Water.Id, 9, Rand(400));

        PlanPreview preview = f.Budget.Preview([lower.Id, f.Proposal.Id], May2027).Value;

        preview.Proposals[0].IsBlocked.ShouldBeFalse();
        preview.Proposals[1].Conflict.ShouldNotBeNull().ProposalId.ShouldBe(lower.Id);
        Amounts(preview.Lines.ShouldHaveSingleItem()).ShouldBe([500m, 500m, 500m, 500m, 500m, 500m, 500m, 500m, 400m, 400m, 400m, 400m]);
    }

    [Test]
    public void ProposalsThatChangeDifferentLinesAreBothApplied()
    {
        Fixture f = NewFixture();
        Proposal rates = f.Budget.CreateProposal("Higher rates").Value;
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(900));
        f.Budget.StageDatedChange(rates.Id, f.Rates.Id, 6, Rand(350));

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id, rates.Id], May2027).Value;

        preview.Proposals.ShouldAllBe(p => !p.IsBlocked);
        preview.Lines.Select(l => l.Name).ShouldBe(["Water", "Rates"], ignoreOrder: true);
    }

    [Test]
    public void EventAmountsInDifferentMonthsOfOneLineDoNotConflict()
    {
        Fixture f = NewFixture();
        Proposal other = f.Budget.CreateProposal("Second service").Value;
        f.Budget.StageEventAmount(f.Proposal.Id, f.Service.Id, 6, Rand(2000), May2027);
        f.Budget.StageEventAmount(other.Id, f.Service.Id, 11, Rand(2500), May2027);

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id, other.Id], May2027).Value;

        preview.Proposals.ShouldAllBe(p => !p.IsBlocked);
        PreviewedLine service = preview.Lines.ShouldHaveSingleItem();
        Amounts(service)[5].ShouldBe(2000m);
        Amounts(service)[10].ShouldBe(2500m);
    }

    [Test]
    public void AConditionalChangeCountsFromItsTriggersMonth()
    {
        Fixture f = NewFixture();
        Proposal conditional = f.Budget.CreateProposal("When school starts").Value;
        Proposal september = f.Budget.CreateProposal("September service").Value;
        f.Budget.StageEventAmount(f.Proposal.Id, f.Service.Id, 6, Rand(2000), May2027);
        f.Budget.StageConditionalChange(conditional.Id, f.Service.Id, f.School.Id, null, Rand(100));
        f.Budget.StageEventAmount(september.Id, f.Service.Id, 9, Rand(2500), May2027);

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id, conditional.Id, september.Id], May2027).Value;

        ItShouldLetAJuneAmountBeBesideAChangeFromAugust();
        ItShouldBlockASeptemberAmount();

        void ItShouldLetAJuneAmountBeBesideAChangeFromAugust()
        {
            preview.Proposals[0].IsBlocked.ShouldBeFalse();
            preview.Proposals[1].IsBlocked.ShouldBeFalse();
        }

        void ItShouldBlockASeptemberAmount() => preview.Proposals[2].Conflict.ShouldNotBeNull().ShouldSatisfyAllConditions(
            c => c.ProposalId.ShouldBe(conditional.Id),
            c => c.LineId.ShouldBe(f.Service.Id),
            c => c.Months.ShouldBe([9]));
    }

    [Test]
    public void ABlockedProposalDoesNotBlockTheOnesAfterIt()
    {
        Fixture f = NewFixture();
        Proposal both = f.Budget.CreateProposal("Water and rates").Value;
        Proposal rates = f.Budget.CreateProposal("Higher rates").Value;
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 6, Rand(900));
        f.Budget.StageDatedChange(both.Id, f.Water.Id, 7, Rand(400));
        f.Budget.StageDatedChange(both.Id, f.Rates.Id, 7, Rand(310));
        f.Budget.StageDatedChange(rates.Id, f.Rates.Id, 6, Rand(350));

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id, both.Id, rates.Id], May2027).Value;

        preview.Proposals.Select(p => p.IsBlocked).ShouldBe([false, true, false]);
        Amounts(preview.Lines.Single(l => l.Id == f.Rates.Id))[5..].ShouldAllBe(m => m == 350m);
    }

    [Test]
    public void ChangesToANewLineNeverConflict()
    {
        Fixture f = NewFixture();
        Proposal other = f.Budget.CreateProposal("Another gym").Value;
        ProposalChange gym = f.Budget.StageNewLine(f.Proposal.Id, NewLineIn(f, "Gym"), Members, Tags).Value;
        ProposalChange otherGym = f.Budget.StageNewLine(other.Id, NewLineIn(f, "Gym"), Members, Tags).Value;
        f.Budget.StageDatedChange(f.Proposal.Id, gym.NewLineId!.Value, 6, Rand(450));
        f.Budget.StageDatedChange(other.Id, otherGym.NewLineId!.Value, 6, Rand(500));

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id, other.Id], May2027).Value;

        preview.Proposals.ShouldAllBe(p => !p.IsBlocked);
        preview.Lines.Count.ShouldBe(2);
        preview.Lines.ShouldAllBe(l => l.IsNew);
    }

    // ---- the months a change changes

    [Test]
    public void ANewLineChangesNoMonthOfThePlan()
    {
        Fixture f = NewFixture();
        ProposalChange gym = f.Budget.StageNewLine(f.Proposal.Id, NewLineIn(f, "Gym"), Members, Tags).Value;

        gym.MonthsChanged(5, new Dictionary<TriggerId, int>()).ShouldBeEmpty();
    }

    [Test]
    public void AConditionalChangeWhoseTriggerIsUnknownChangesNoMonth()
    {
        Fixture f = NewFixture();
        ProposalChange change = f.Budget.StageConditionalChange(f.Proposal.Id, f.Water.Id, f.School.Id, 10m, null).Value;

        change.MonthsChanged(5, new Dictionary<TriggerId, int>()).ShouldBeEmpty();
        change.MonthsChanged(5, new Dictionary<TriggerId, int> { [f.School.Id] = 3 }).ShouldBe([5, 6, 7, 8, 9, 10, 11, 12]);
    }

    [Test]
    public void AnEventAmountInAFrozenMonthChangesNoMonth()
    {
        Fixture f = NewFixture();
        ProposalChange change = f.Budget.StageEventAmount(f.Proposal.Id, f.Service.Id, 6, Rand(1), May2027).Value;

        change.MonthsChanged(7, new Dictionary<TriggerId, int>()).ShouldBeEmpty();
        change.MonthsChanged(5, new Dictionary<TriggerId, int>()).ShouldBe([6]);
    }

    // ---- helpers

    private static IReadOnlySet<UserId> Members { get; } = new HashSet<UserId> { Wilma };

    private static IReadOnlySet<BeneficiaryTagId> Tags { get; } = new HashSet<BeneficiaryTagId>();

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static decimal[] Amounts(PreviewedLine line) => [.. line.Months.Select(m => m.Amount.Amount)];

    private static decimal[] Planned(Line line)
    {
        decimal[] months = new decimal[12];
        foreach (PlannedAmount planned in line.PlannedAmounts)
        {
            months[planned.Month - 1] = planned.Amount.Amount;
        }

        return months;
    }

    private static NewLine NewLineIn(Fixture f, string name) => new(
        f.Home.Id, name, LineDirection.Expense, LineType.Fixed, [new Payer(Wilma, 100)], Beneficiary.Household);

    private static Fixture NewFixture()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        Line water = AddLine(budget, home, "Water", LineType.Fixed);
        Line rates = AddLine(budget, home, "Rates", LineType.Fixed);
        Line service = AddLine(budget, home, "Car service", LineType.Event);
        budget.Commit(1, [new LineAmount(water.Id, Rand(500)), new LineAmount(rates.Id, Rand(300))], new DateOnly(2027, 1, 1));
        Trigger school = budget.AddTrigger("New school", 8, May2027).Value;
        Proposal proposal = budget.CreateProposal("Move to the new school").Value;
        budget.ClearDomainEvents();

        return new Fixture(budget, home, water, rates, service, school, proposal);
    }

    private static Line AddLine(BudgetAggregate budget, Category home, string name, LineType lineType)
    {
        Line line = budget.AddLine(
            new NewLine(home.Id, name, LineDirection.Expense, lineType, [new Payer(Wilma, 100)], Beneficiary.Household),
            Members,
            Tags).Value;
        budget.ClearDomainEvents();
        return line;
    }

    private sealed record Fixture(
        BudgetAggregate Budget,
        Category Home,
        Line Water,
        Line Rates,
        Line Service,
        Trigger School,
        Proposal Proposal);

    // A conflict's months are a list, so compare them by their items
    private sealed class ConflictComparer : IEqualityComparer<ProposalConflict?>
    {
        public bool Equals(ProposalConflict? x, ProposalConflict? y) =>
            x is not null && y is not null
            && x.ProposalId == y.ProposalId
            && x.ProposalName == y.ProposalName
            && x.LineId == y.LineId
            && x.LineName == y.LineName
            && x.Months.SequenceEqual(y.Months);

        public int GetHashCode(ProposalConflict? obj) => obj?.LineId.GetHashCode() ?? 0;
    }
}
