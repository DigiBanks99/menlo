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
/// Removals of the plan's changes staged into a proposal: staged, previewed as removing them from the plan would work
/// out, blocked by a clash, committed and carried by year copy, with the current month pinned to May 2027.
/// </summary>
public sealed class BudgetRemovalProposalTests
{
    private static readonly UserId Anna = UserId.NewId();
    private static readonly DateOnly January2027 = new(2027, 1, 1);
    private static readonly DateOnly May2027 = new(2027, 5, 1);
    private static readonly DateOnly October2027 = new(2027, 10, 1);

    // ---- staging

    [Test]
    [Arguments(ProposalChangeKind.Override)]
    [Arguments(ProposalChangeKind.EventAmount)]
    [Arguments(ProposalChangeKind.YearlyChange)]
    [Arguments(ProposalChangeKind.SeasonalVariation)]
    [Arguments(ProposalChangeKind.ConditionalChange)]
    public void ARemovalIsStagedOnceAndTakingItOutLeavesThePlanAsItWas(ProposalChangeKind kind)
    {
        Fixture f = NewFixture();
        decimal[] before = StoredOf(f.LineOf(kind));

        ProposalChange staged = Stage(f, f.Proposal, kind).Value;
        ProposalChange again = Stage(f, f.Proposal, kind).Value;

        again.ShouldBeSameAs(staged);
        f.Proposal.Changes.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            c => c.Kind.ShouldBe(ProposalChangeKind.Removal),
            c => c.LineId.ShouldBe(f.LineOf(kind).Id),
            c => c.Removes.ShouldBe(f.Removes(kind)));
        AmountsOf(f, kind).ShouldNotBe(before);
        StoredOf(f.LineOf(kind)).ShouldBe(before);

        f.Budget.TakeOutProposalChange(f.Proposal.Id, staged.Id).IsSuccess.ShouldBeTrue();
        f.Budget.Preview([f.Proposal.Id], May2027).Value.Lines.ShouldBeEmpty();
        StoredOf(f.LineOf(kind)).ShouldBe(before);
    }

    [Test]
    public void ARemovalIsRefusedForTheReasonsThePlansOwnAre()
    {
        Fixture f = NewFixture();
        LineId fixedLine = f.Rates.Id;

        f.Budget.StageRemoval(ProposalId.NewId(), fixedLine, f.Removes(ProposalChangeKind.Override), May2027).Error.ShouldBeOfType<ProposalNotFoundError>();
        Refused(LineId.NewId(), f.Removes(ProposalChangeKind.Override)).ShouldBeOfType<LineNotFoundError>();
        Refused(fixedLine, RemovedChange.InMonth(ProposalChangeKind.Override, 13)).ShouldBeOfType<InvalidMonthError>();
        Refused(fixedLine, RemovedChange.InMonth(ProposalChangeKind.Override, 4)).ShouldBeOfType<OverrideMonthFrozenError>();
        Refused(fixedLine, RemovedChange.InMonth(ProposalChangeKind.Override, 8)).ShouldBeOfType<OverrideNotFoundError>();
        Refused(f.Service.Id, RemovedChange.InMonth(ProposalChangeKind.EventAmount, 4)).ShouldBeOfType<EventAmountMonthFrozenError>();
        Refused(f.Service.Id, RemovedChange.InMonth(ProposalChangeKind.EventAmount, 8)).ShouldBeOfType<EventAmountNotFoundError>();
        Refused(fixedLine, RemovedChange.InMonth(ProposalChangeKind.EventAmount, 9)).ShouldBeOfType<NotAnEventLineError>();
        Refused(fixedLine, RemovedChange.WithId(ProposalChangeKind.YearlyChange, Guid.NewGuid())).ShouldBeOfType<YearlyChangeNotFoundError>();
        Refused(fixedLine, RemovedChange.WithId(ProposalChangeKind.SeasonalVariation, Guid.NewGuid())).ShouldBeOfType<SeasonalVariationNotFoundError>();
        Refused(fixedLine, RemovedChange.WithId(ProposalChangeKind.ConditionalChange, Guid.NewGuid())).ShouldBeOfType<ConditionalChangeNotFoundError>();
        Refused(fixedLine, RemovedChange.WithId(ProposalChangeKind.PayersChange, Guid.NewGuid())).ShouldBeOfType<InvalidProposalChangeError>();
        Refused(fixedLine, RemovedChange.InMonth(ProposalChangeKind.YearlyChange, 7)).ShouldBeOfType<InvalidProposalChangeError>();
        Refused(fixedLine, RemovedChange.WithId(ProposalChangeKind.Override, Guid.NewGuid())).ShouldBeOfType<InvalidProposalChangeError>();
        f.Proposal.Changes.ShouldBeEmpty();

        BudgetError Refused(LineId line, RemovedChange removes) => f.Budget.StageRemoval(f.Proposal.Id, line, removes, May2027).Error;
    }

    [Test]
    [Arguments(ProposalChangeKind.Override)]
    [Arguments(ProposalChangeKind.EventAmount)]
    public void AnAmountAndTheRemovalOfTheSameMonthTakeEachOthersPlace(ProposalChangeKind kind)
    {
        Fixture f = NewFixture();
        Stage(f, f.Proposal, kind).IsSuccess.ShouldBeTrue();

        StageAmount().IsSuccess.ShouldBeTrue();
        f.Proposal.Changes.ShouldHaveSingleItem().Kind.ShouldBe(kind);

        Stage(f, f.Proposal, kind).IsSuccess.ShouldBeTrue();
        f.Proposal.Changes.ShouldHaveSingleItem().Kind.ShouldBe(ProposalChangeKind.Removal);

        Result<ProposalChange, BudgetError> StageAmount() => kind == ProposalChangeKind.Override
            ? f.Budget.StageOverride(f.Proposal.Id, f.Rates.Id, 9, Rand(5_000), May2027)
            : f.Budget.StageEventAmount(f.Proposal.Id, f.Service.Id, 9, Rand(5_000), May2027);
    }

    // ---- preview and commit

    [Test]
    [Arguments(ProposalChangeKind.Override)]
    [Arguments(ProposalChangeKind.EventAmount)]
    [Arguments(ProposalChangeKind.YearlyChange)]
    [Arguments(ProposalChangeKind.SeasonalVariation)]
    [Arguments(ProposalChangeKind.ConditionalChange)]
    public void ThePreviewIsThePlanAfterTheSameRemovalAndTheCommitGivesThePreview(ProposalChangeKind kind)
    {
        Fixture staged = NewFixture();
        Fixture direct = NewFixture();
        Stage(staged, staged.Proposal, kind).IsSuccess.ShouldBeTrue();
        RemoveFromPlan(direct, kind);

        PlanPreview preview = staged.Budget.Preview([staged.Proposal.Id], May2027).Value;
        staged.Budget.CommitProposal(staged.Proposal.Id, May2027).IsSuccess.ShouldBeTrue();

        foreach (PreviewedLine line in preview.Lines)
        {
            decimal[] previewed = [.. line.Months.Select(m => m.Amount.Amount)];
            previewed.ShouldBe(StoredOf(direct.Budget.Lines.Single(l => l.Name == line.Name)), line.Name);
            StoredOf(staged.Budget.Lines.Single(l => l.Name == line.Name)).ShouldBe(previewed, line.Name);
        }

        staged.LineOf(kind).Has(staged.Removes(kind)).ShouldBeFalse();
    }

    [Test]
    public void ThePreviewListsTheChangesTheLineWouldHave()
    {
        Fixture f = NewFixture();
        Stage(f, f.Proposal, ProposalChangeKind.YearlyChange);
        ProposalChange added = f.Budget.StageYearlyChange(f.Proposal.Id, f.Rates.Id, 10, 3m, null, May2027).Value;

        PreviewedLine rates = f.Budget.Preview([f.Proposal.Id], May2027).Value.Lines.Single(l => l.Name == "Rates");

        rates.YearlyChanges.ShouldHaveSingleItem().Id.Value.ShouldBe(added.Id.Value);
        rates.SeasonalVariations.Count.ShouldBe(1);
        rates.ConditionalChanges.Count.ShouldBe(1);
    }

    [Test]
    [Arguments(ProposalChangeKind.Override)]
    [Arguments(ProposalChangeKind.EventAmount)]
    public void AMonthThatHasSinceFrozenKeepsItsAmount(ProposalChangeKind kind)
    {
        Fixture f = NewFixture();
        decimal[] before = StoredOf(f.LineOf(kind));
        Stage(f, f.Proposal, kind).IsSuccess.ShouldBeTrue();

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id], October2027).Value;
        f.Budget.CommitProposal(f.Proposal.Id, October2027).IsSuccess.ShouldBeTrue();

        preview.Lines.Single(l => l.Id == f.LineOf(kind).Id).Months.Select(m => m.Amount.Amount).ShouldBe(before);
        StoredOf(f.LineOf(kind)).ShouldBe(before);
        f.LineOf(kind).Has(f.Removes(kind)).ShouldBeTrue();
    }

    // ---- clashes

    [Test]
    [Arguments(ProposalChangeKind.Override, 9, 8)]
    [Arguments(ProposalChangeKind.YearlyChange, 7, 6)]
    [Arguments(ProposalChangeKind.SeasonalVariation, 12, 10)]
    [Arguments(ProposalChangeKind.ConditionalChange, 11, 10)]
    public void ARemovalClashesOnlyInTheMonthsTheRemovedChangeShapes(ProposalChangeKind kind, int inside, int outside)
    {
        Fixture f = NewFixture();
        Proposal other = f.Budget.CreateProposal("Other").Value;
        Stage(f, f.Proposal, kind).IsSuccess.ShouldBeTrue();
        ProposalChange clashing = f.Budget.StageOverride(other.Id, f.Rates.Id, inside, Rand(1), May2027).Value;

        Conflict().ShouldNotBeNull().Months.ShouldBe([inside]);

        f.Budget.TakeOutProposalChange(other.Id, clashing.Id).IsSuccess.ShouldBeTrue();
        f.Budget.StageOverride(other.Id, f.Rates.Id, outside, Rand(1), May2027).IsSuccess.ShouldBeTrue();
        Conflict().ShouldBeNull();

        ProposalConflict? Conflict() => f.Budget.Preview([f.Proposal.Id, other.Id], May2027).Value.Proposals
            .Single(p => p.Id == other.Id).Conflict;
    }

    // ---- the plan's change goes

    [Test]
    [Arguments(ProposalChangeKind.Override)]
    [Arguments(ProposalChangeKind.EventAmount)]
    [Arguments(ProposalChangeKind.YearlyChange)]
    [Arguments(ProposalChangeKind.SeasonalVariation)]
    [Arguments(ProposalChangeKind.ConditionalChange)]
    public void RemovingAChangeFromThePlanTakesItsRemovalOutOfEveryProposal(ProposalChangeKind kind)
    {
        Fixture f = NewFixture();
        Proposal other = f.Budget.CreateProposal("Other").Value;
        Stage(f, f.Proposal, kind);
        Stage(f, other, kind);
        ProposalChange kept = f.Budget.StageYearlyChange(other.Id, f.Service.Id == f.LineOf(kind).Id ? f.Rates.Id : f.LineOf(kind).Id, 8, 1m, null, May2027).Value;

        RemoveFromPlan(f, kind);

        f.Proposal.Changes.ShouldBeEmpty();
        other.Changes.ShouldBe([kept]);
    }

    [Test]
    public void CommittingARemovalTakesTheSameRemovalOutOfTheOtherProposals()
    {
        Fixture f = NewFixture();
        Proposal other = f.Budget.CreateProposal("Other").Value;
        Stage(f, f.Proposal, ProposalChangeKind.YearlyChange);
        Stage(f, other, ProposalChangeKind.YearlyChange);

        f.Budget.CommitProposal(f.Proposal.Id, May2027).IsSuccess.ShouldBeTrue();

        other.Changes.ShouldBeEmpty();
    }

    [Test]
    public void APercentageThatClearsALinesChangesInThePlanTakesTheirRemovalsOut()
    {
        Fixture f = NewFixture();
        Line gas = f.Budget.AddLine(
            new NewLine(f.Rates.CategoryId, "Gas", LineDirection.Expense, LineType.Fixed, [new Payer(Anna, 100)], Beneficiary.Household),
            new HashSet<UserId> { Anna },
            new HashSet<BeneficiaryTagId>()).Value;
        Stage(f, f.Proposal, ProposalChangeKind.YearlyChange);
        Stage(f, f.Proposal, ProposalChangeKind.SeasonalVariation);
        Stage(f, f.Proposal, ProposalChangeKind.ConditionalChange);
        ProposalChange kept = Stage(f, f.Proposal, ProposalChangeKind.Override).Value;

        f.Budget.SetPercentage(f.Rates.Id, Percentage.Create(50m, PercentageBase.OfLine(gas.Id)).Value, May2027).IsSuccess.ShouldBeTrue();
        f.Budget.SetPercentage(f.Rates.Id, null, May2027).IsSuccess.ShouldBeTrue();

        f.Proposal.Changes.ShouldBe([kept]);
    }

    // ---- year copy

    [Test]
    [Arguments(ProposalChangeKind.EventAmount)]
    [Arguments(ProposalChangeKind.YearlyChange)]
    [Arguments(ProposalChangeKind.SeasonalVariation)]
    [Arguments(ProposalChangeKind.ConditionalChange)]
    public void YearCopyCarriesARemovalOntoNextYearsCopyOfTheChange(ProposalChangeKind kind)
    {
        Fixture f = NewFixture();
        Stage(f, f.Proposal, kind).IsSuccess.ShouldBeTrue();

        BudgetAggregate next = f.Budget.CopyToNextYear([], October2027).Value;

        ProposalChange carried = next.Proposals.ShouldHaveSingleItem().Changes.ShouldHaveSingleItem();
        Line line = next.Lines.Single(l => l.Name == f.LineOf(kind).Name);
        carried.LineId.ShouldBe(line.Id);
        carried.Removes.ShouldNotBeNull().Kind.ShouldBe(kind);
        line.Has(carried.Removes!).ShouldBeTrue();
        next.CommitProposal(carried.ProposalId, new DateOnly(2028, 1, 1)).IsSuccess.ShouldBeTrue();
        line.Has(carried.Removes!).ShouldBeFalse();
    }

    [Test]
    public void YearCopyLeavesOutARemovalOfWhatItDoesntCarryAndKeepsTheProposal()
    {
        Fixture f = NewFixture();
        Stage(f, f.Proposal, ProposalChangeKind.Override);
        Proposal follows = f.Budget.CreateProposal("Follows").Value;
        Stage(f, follows, ProposalChangeKind.ConditionalChange);

        BudgetAggregate next = f.Budget.CopyToNextYear([new TriggerChoice(f.School.Id, Realized: true)], October2027).Value;

        next.Proposals.ShouldContain(p => p.Name == "Move");
        next.Proposals.SelectMany(p => p.Changes).ShouldBeEmpty();
    }

    // ---- helpers

    private static Result<ProposalChange, BudgetError> Stage(Fixture f, Proposal proposal, ProposalChangeKind kind) =>
        f.Budget.StageRemoval(proposal.Id, f.LineOf(kind).Id, f.Removes(kind), May2027);

    private static void RemoveFromPlan(Fixture f, ProposalChangeKind kind)
    {
        RemovedChange removes = f.Removes(kind);
        bool removed = kind switch
        {
            ProposalChangeKind.Override => f.Budget.RemoveOverride(f.Rates.Id, 9, May2027).IsSuccess,
            ProposalChangeKind.EventAmount => f.Budget.RemoveEventAmount(f.Service.Id, 9, May2027).IsSuccess,
            ProposalChangeKind.YearlyChange => f.Budget.RemoveYearlyChange(f.Rates.Id, new YearlyChangeId(removes.Id!.Value), May2027).IsSuccess,
            ProposalChangeKind.SeasonalVariation => f.Budget.RemoveSeasonalVariation(f.Rates.Id, new SeasonalVariationId(removes.Id!.Value), May2027).IsSuccess,
            _ => f.Budget.RemoveConditionalChange(f.Rates.Id, new ConditionalChangeId(removes.Id!.Value), May2027).IsSuccess
        };
        removed.ShouldBeTrue();
    }

    private static decimal[] AmountsOf(Fixture f, ProposalChangeKind kind) =>
        [.. f.Budget.Preview([f.Proposal.Id], May2027).Value.Lines.Single(l => l.Id == f.LineOf(kind).Id).Months.Select(m => m.Amount.Amount)];

    private static decimal[] StoredOf(Line line) =>
        [.. Enumerable.Range(1, 12).Select(month => line.PlannedAmounts.FirstOrDefault(p => p.Month == month)?.Amount.Amount ?? 0m)];

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    // Rates plans R1 000 a month, 7% more from July, R300 more in June and December, R200 more from School's month,
    // November, and R4 000 in September only. Service plans R900 in September and Tithe is 10% of Rates
    private static Fixture NewFixture()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        Line rates = AddLine("Rates", LineType.Fixed);
        Line service = AddLine("Service", LineType.Event);
        Line tithe = AddLine("Tithe", LineType.Fixed);
        budget.Commit(1, [new LineAmount(rates.Id, Rand(1_000))], January2027).IsSuccess.ShouldBeTrue();
        budget.SetPercentage(tithe.Id, Percentage.Create(10m, PercentageBase.OfLine(rates.Id)).Value, January2027).IsSuccess.ShouldBeTrue();
        Trigger school = budget.AddTrigger("School", 11, May2027).Value;
        budget.AddYearlyChange(rates.Id, 7, 7m, null, May2027).IsSuccess.ShouldBeTrue();
        budget.AddSeasonalVariation(rates.Id, [6, 12], null, Rand(300), May2027).IsSuccess.ShouldBeTrue();
        budget.AddConditionalChange(rates.Id, school.Id, null, Rand(200), May2027).IsSuccess.ShouldBeTrue();
        budget.Override(rates.Id, 9, Rand(4_000), May2027).IsSuccess.ShouldBeTrue();
        budget.SetEventAmount(service.Id, 9, Rand(900), May2027).IsSuccess.ShouldBeTrue();

        return new Fixture(budget, rates, service, school, budget.CreateProposal("Move").Value);

        Line AddLine(string name, LineType type) => budget.AddLine(
            new NewLine(home.Id, name, LineDirection.Expense, type, [new Payer(Anna, 100)], Beneficiary.Household),
            new HashSet<UserId> { Anna },
            new HashSet<BeneficiaryTagId>()).Value;
    }

    private sealed record Fixture(BudgetAggregate Budget, Line Rates, Line Service, Trigger School, Proposal Proposal)
    {
        private readonly Guid _yearly = Rates.YearlyChanges.Single().Id.Value;
        private readonly Guid _seasonal = Rates.SeasonalVariations.Single().Id.Value;
        private readonly Guid _conditional = Rates.ConditionalChanges.Single().Id.Value;

        public Line LineOf(ProposalChangeKind kind) => kind == ProposalChangeKind.EventAmount ? Service : Rates;

        public RemovedChange Removes(ProposalChangeKind kind) => kind switch
        {
            ProposalChangeKind.YearlyChange => RemovedChange.WithId(kind, _yearly),
            ProposalChangeKind.SeasonalVariation => RemovedChange.WithId(kind, _seasonal),
            ProposalChangeKind.ConditionalChange => RemovedChange.WithId(kind, _conditional),
            _ => RemovedChange.InMonth(kind, 9)
        };
    }
}
