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
/// Giving a change staged into a proposal other values, with the current month pinned to May 2027.
/// </summary>
public sealed class BudgetProposalChangeEditTests
{
    private static readonly UserId Anna = UserId.NewId();
    private static readonly UserId Ben = UserId.NewId();
    private static readonly RentalUnitId Cottage = RentalUnitId.NewId();
    private static readonly RentalUnitId Flat = RentalUnitId.NewId();
    private static readonly BeneficiaryTagId Child = BeneficiaryTagId.NewId();
    private static readonly DateOnly January2027 = new(2027, 1, 1);
    private static readonly DateOnly May2027 = new(2027, 5, 1);

    private static IReadOnlySet<UserId> Members { get; } = new HashSet<UserId> { Anna, Ben };

    private static IReadOnlySet<RentalUnitId> Units { get; } = new HashSet<RentalUnitId> { Cottage, Flat };

    private static IReadOnlySet<BeneficiaryTagId> Tags { get; } = new HashSet<BeneficiaryTagId> { Child };

    // ---- each kind

    [Test]
    [Arguments(ProposalChangeKind.DatedChange)]
    [Arguments(ProposalChangeKind.EventAmount)]
    [Arguments(ProposalChangeKind.Override)]
    public void AnAmountInAMonthTakesAnotherMonthAndAmountAndKeepsTheRest(ProposalChangeKind kind)
    {
        Fixture f = NewFixture();
        ProposalChange change = Stage(f, kind);
        ProposalChange after = f.Budget.StageNewTrigger(f.Proposal.Id, "Later", 9, May2027).Value;
        LineId? line = change.LineId;

        ProposalChange edited = Edit(f, change, new(Month: 10)).Value;
        edited.ShouldBeSameAs(change);
        (edited.Kind, edited.LineId, edited.Month, edited.Amount).ShouldBe((kind, line, 10, Rand(800)));

        Edit(f, change, new(Amount: Rand(650))).IsSuccess.ShouldBeTrue();
        (change.Month, change.Amount).ShouldBe((10, Rand(650)));
        f.Proposal.Changes.ShouldBe([change, after]);
        f.Rates.Changes.Select(c => c.Amount).ShouldBe([Rand(1_000)]);
        f.Service.EventAmounts.ShouldBeEmpty();
        f.Rates.Overrides.ShouldBeEmpty();
    }

    [Test]
    [Arguments(ProposalChangeKind.YearlyChange)]
    [Arguments(ProposalChangeKind.SeasonalVariation)]
    [Arguments(ProposalChangeKind.ConditionalChange)]
    public void ARiseTakesAnAmountInPlaceOfItsPercentageAndBack(ProposalChangeKind kind)
    {
        Fixture f = NewFixture();
        ProposalChange change = Stage(f, kind);

        Edit(f, change, new(Amount: Rand(-50))).IsSuccess.ShouldBeTrue();
        (change.Percent, change.Amount).ShouldBe((null, Rand(-50)));

        Edit(f, change, new(Percent: 12m)).IsSuccess.ShouldBeTrue();
        (change.Percent, change.Amount).ShouldBe((12m, null));

        ProposalChangeEdit when = kind switch
        {
            ProposalChangeKind.YearlyChange => new(Month: 11),
            ProposalChangeKind.SeasonalVariation => new(Months: [12, 6]),
            _ => new(TriggerId: f.Loan.Id)
        };
        Edit(f, change, when).IsSuccess.ShouldBeTrue();
        change.Percent.ShouldBe(12m);
        change.Month.ShouldBe(kind == ProposalChangeKind.YearlyChange ? 11 : null);
        change.Months.ShouldBe(kind == ProposalChangeKind.SeasonalVariation ? [6, 12] : null);
        change.TriggerId.ShouldBe(kind == ProposalChangeKind.ConditionalChange ? f.Loan.Id : null);
        Edit(f, change, new(Percent: 5m, Amount: Rand(5))).IsFailure.ShouldBeTrue();
        change.Percent.ShouldBe(12m);
    }

    [Test]
    public void WhoPaysTakesOtherPayersMonthAndTrigger()
    {
        Fixture f = NewFixture();
        ProposalChange dated = Stage(f, ProposalChangeKind.PayersChange);
        ProposalChange triggered = Stage(f, ProposalChangeKind.TriggeredPayers);
        Payer[] half = [new(Anna, 50), new(Ben, 50)];

        Edit(f, dated, new(Payers: half)).IsSuccess.ShouldBeTrue();
        Edit(f, dated, new(Month: 9)).IsSuccess.ShouldBeTrue();
        Edit(f, triggered, new(TriggerId: f.Loan.Id, Payers: half)).IsSuccess.ShouldBeTrue();

        (dated.Month, triggered.TriggerId).ShouldBe((9, f.Loan.Id));
        dated.Payers.ShouldBe(half, ignoreOrder: true);
        triggered.Payers.ShouldBe(half, ignoreOrder: true);
    }

    [Test]
    public void ARentalShareTakesAnotherUnitPercentageMonthAndTrigger()
    {
        Fixture f = NewFixture();
        ProposalChange dated = Stage(f, ProposalChangeKind.RentalShareChange);
        ProposalChange triggered = Stage(f, ProposalChangeKind.TriggeredRentalShare);

        // Each is checked against the other, not against its own old values: 60 + 40 is 100, and 41 more is too much
        Edit(f, dated, new(Percent: 60m, Month: 7)).IsSuccess.ShouldBeTrue();
        Edit(f, triggered, new(RentalUnitId: Flat, Percent: 40m, TriggerId: f.Loan.Id)).IsSuccess.ShouldBeTrue();
        Result<ProposalChange, BudgetError> tooMuch = Edit(f, triggered, new(Percent: 41m));

        (dated.RentalUnitId, dated.Percent, dated.Month).ShouldBe((Cottage, 60m, 7));
        (triggered.RentalUnitId, triggered.Percent, triggered.TriggerId).ShouldBe((Flat, 40m, f.Loan.Id));
        tooMuch.Error.ShouldBeOfType<InvalidRentalShareError>();
    }

    [Test]
    public void APercentageTakesAnotherRateOrIsCleared()
    {
        Fixture f = NewFixture();
        ProposalChange change = Stage(f, ProposalChangeKind.PercentageChange);

        Edit(f, change, new(Percentage: new PercentageChange(Percentage.Create(15m, PercentageBase.OfLine(f.Rates.Id)).Value))).IsSuccess.ShouldBeTrue();
        change.Percentage!.Rate.ShouldBe(15m);

        Edit(f, change, new(Percentage: new PercentageChange(null))).IsSuccess.ShouldBeTrue();
        change.Percentage.ShouldBeNull();

        // Rates can't follow Tithe, which follows Rates in the plan
        ProposalChange rates = f.Budget.StagePercentage(f.Proposal.Id, f.Rates.Id, Percentage.Create(5m, PercentageBase.OfLine(f.Water.Id)).Value).Value;
        Edit(f, rates, new(Percentage: new PercentageChange(Percentage.Create(5m, PercentageBase.OfLine(f.Rates.Id)).Value)))
            .Error.ShouldBeOfType<PercentageCycleError>();
    }

    [Test]
    public void ANewLineTakesAnotherNameTypePayersAndBeneficiaryAndKeepsItsPlace()
    {
        Fixture f = NewFixture();
        ProposalChange line = Stage(f, ProposalChangeKind.NewLine);
        LineId id = line.NewLineId!.Value;

        Edit(f, line, new(Name: "  Music lessons ", LineType: LineType.Provision, Payers: [new Payer(Ben, 100)], Beneficiary: Beneficiary.ForTag(Child)))
            .IsSuccess.ShouldBeTrue();

        line.ShouldSatisfyAllConditions(
            l => l.NewLineId.ShouldBe(id),
            l => l.CategoryId.ShouldBe(f.Rates.CategoryId),
            l => l.LineName.ShouldBe("Music lessons"),
            l => l.LineType.ShouldBe(LineType.Provision),
            l => l.Direction.ShouldBe(LineDirection.Expense),
            l => l.CanBeCut.ShouldBeTrue(),
            l => l.Payers.ShouldBe([new Payer(Ben, 100)]),
            l => l.BeneficiaryTagId.ShouldBe(Child));
        Edit(f, line, new(Name: " ")).Error.ShouldBeOfType<InvalidLineNameError>();
        Edit(f, line, new(Payers: [new Payer(UserId.NewId(), 100)])).Error.ShouldBeOfType<PayerNotAMemberError>();
        Edit(f, line, new(Beneficiary: Beneficiary.ForTag(BeneficiaryTagId.NewId()))).Error.ShouldBeOfType<BeneficiaryTagNotFoundError>();
        line.LineName.ShouldBe("Music lessons");
    }

    [Test]
    public void ANewLineCantBecomeATypeTheChangesStagedToItDontFit()
    {
        Fixture f = NewFixture();
        ProposalChange typed = Stage(f, ProposalChangeKind.NewLine);
        ProposalChange follower = Stage(f, ProposalChangeKind.NewLine);
        ProposalChange happens = f.Budget.StageNewLine(
            f.Proposal.Id,
            new NewLine(f.Rates.CategoryId, "Party", LineDirection.Expense, LineType.Event, [new Payer(Anna, 100)], Beneficiary.Household),
            Members,
            Tags).Value;
        ProposalChange free = Stage(f, ProposalChangeKind.NewLine);
        f.Budget.StageDatedChange(f.Proposal.Id, typed.NewLineId!.Value, 6, Rand(100)).IsSuccess.ShouldBeTrue();
        f.Budget.StagePercentage(f.Proposal.Id, follower.NewLineId!.Value, Percentage.Create(5m, PercentageBase.OfLine(f.Rates.Id)).Value).IsSuccess.ShouldBeTrue();
        f.Budget.StageEventAmount(f.Proposal.Id, happens.NewLineId!.Value, 6, Rand(100), May2027).IsSuccess.ShouldBeTrue();

        Edit(f, typed, new(LineType: LineType.Event)).Error.ShouldBeOfType<InvalidProposalChangeError>();
        Edit(f, follower, new(LineType: LineType.Event)).Error.ShouldBeOfType<EventLineCannotFollowError>();
        Edit(f, happens, new(LineType: LineType.Fixed)).Error.ShouldBeOfType<InvalidProposalChangeError>();
        Edit(f, free, new(LineType: LineType.Event)).IsSuccess.ShouldBeTrue();
        Edit(f, typed, new(LineType: LineType.Variable)).IsSuccess.ShouldBeTrue();
    }

    [Test]
    [Arguments(ProposalChangeKind.NewTrigger)]
    [Arguments(ProposalChangeKind.TriggerChange)]
    public void ATriggerTakesAnotherNameOrMonthAndKeepsWhatIsLeftOut(ProposalChangeKind kind)
    {
        Fixture f = NewFixture();
        ProposalChange change = Stage(f, kind);

        ProposalChange edited = Edit(f, change, new(Month: 11)).Value;
        edited.ShouldBeSameAs(change);
        (change.Month, change.TriggerName).ShouldBe((11, "Moved"));

        Edit(f, change, new(Name: "Renamed")).IsSuccess.ShouldBeTrue();
        (change.Kind, change.Month, change.TriggerName).ShouldBe((kind, 11, "Renamed"));
        Edit(f, change, new(Month: 4)).Error.ShouldBeOfType<TriggerMonthFrozenError>();
        change.Month.ShouldBe(11);
        f.School.ExpectedMonth.ShouldBe(8);
    }

    // ---- refusals

    [Test]
    public void EveryKindButARemovalRefusesNothingAndWhatItDoesntHave()
    {
        foreach (ProposalChangeKind kind in Enum.GetValues<ProposalChangeKind>())
        {
            Fixture f = NewFixture();
            ProposalChange change = Stage(f, kind);
            ProposalChangeEdit foreign = kind is ProposalChangeKind.NewLine or ProposalChangeKind.NewTrigger or ProposalChangeKind.TriggerChange
                ? new(Amount: Rand(5), Name: "Name")
                : new(Name: "Name");

            Edit(f, change, new()).Error.ShouldBeOfType<InvalidProposalChangeError>(kind.ToString());
            string message = Edit(f, change, foreign).Error.ShouldBeOfType<InvalidProposalChangeError>(kind.ToString()).Message;
            message.ShouldContain(kind == ProposalChangeKind.Removal ? "no values" : "can be edited by its", customMessage: kind.ToString());
        }
    }

    [Test]
    public void AnEditIsRefusedForTheReasonsStagingIs()
    {
        Fixture f = NewFixture();
        ProposalChange dated = Stage(f, ProposalChangeKind.DatedChange);
        ProposalChange single = Stage(f, ProposalChangeKind.Override);
        ProposalChange yearly = Stage(f, ProposalChangeKind.YearlyChange);
        ProposalChange seasonal = Stage(f, ProposalChangeKind.SeasonalVariation);
        ProposalChange conditional = Stage(f, ProposalChangeKind.ConditionalChange);
        ProposalChange payers = Stage(f, ProposalChangeKind.PayersChange);
        ProposalChange share = Stage(f, ProposalChangeKind.RentalShareChange);

        f.Budget.EditProposalChange(ProposalId.NewId(), dated.Id, new(Month: 7), May2027, Members, Tags, Units).Error.ShouldBeOfType<ProposalNotFoundError>();
        f.Budget.EditProposalChange(f.Proposal.Id, ProposalChangeId.NewId(), new(Month: 7), May2027, Members, Tags, Units)
            .Error.ShouldBeOfType<ProposalChangeNotFoundError>();
        Edit(f, dated, new(Month: 13)).Error.ShouldBeOfType<InvalidMonthError>();
        Edit(f, dated, new(Amount: Rand(-1))).Error.ShouldBeOfType<InvalidProposalChangeError>();
        Edit(f, single, new(Month: 4)).Error.ShouldBeOfType<OverrideMonthFrozenError>();
        Edit(f, yearly, new(Month: 4)).Error.ShouldBeOfType<YearlyChangeMonthFrozenError>();
        Edit(f, seasonal, new(Months: [2])).Error.ShouldBeOfType<SeasonalVariationMonthsFrozenError>();
        Edit(f, conditional, new(TriggerId: TriggerId.NewId())).Error.ShouldBeOfType<TriggerNotFoundError>();
        Edit(f, payers, new(Payers: [new Payer(Anna, 90)])).Error.ShouldBeOfType<InvalidPayersError>();
        Edit(f, share, new(RentalUnitId: RentalUnitId.NewId())).Error.ShouldBeOfType<RentalUnitNotFoundError>();
        (dated.Month, dated.Amount, single.Month, yearly.Month).ShouldBe((6, Rand(800), 6, 6));
    }

    [Test]
    public void AnEditThatRepeatsAnotherChangeIsRefused()
    {
        Fixture f = NewFixture();
        ProposalChange june = Stage(f, ProposalChangeKind.DatedChange);
        f.Budget.StageDatedChange(f.Proposal.Id, f.Rates.Id, 9, Rand(900)).IsSuccess.ShouldBeTrue();
        f.Budget.StageDatedChange(f.Proposal.Id, f.Water.Id, 10, Rand(900)).IsSuccess.ShouldBeTrue();
        ProposalChange cottage = Stage(f, ProposalChangeKind.RentalShareChange);
        f.Budget.StageRentalShare(f.Proposal.Id, f.Rates.Id, Flat, 6, 10m, May2027, Units).IsSuccess.ShouldBeTrue();

        Edit(f, june, new(Month: 9)).Error.ShouldBeOfType<InvalidProposalChangeError>().Message.ShouldContain("already has this change");
        Edit(f, june, new(Month: 10)).IsSuccess.ShouldBeTrue();
        Edit(f, cottage, new(RentalUnitId: Flat)).Error.ShouldBeOfType<InvalidProposalChangeError>();
        Edit(f, cottage, new(RentalUnitId: Flat, Month: 7)).IsSuccess.ShouldBeTrue();
        f.Proposal.Changes.Count.ShouldBe(5);
    }

    [Test]
    public void AnOverrideMovedToAMonthWhoseOverrideIsRemovedTakesTheRemovalsPlace()
    {
        Fixture f = NewFixture();
        f.Budget.Override(f.Rates.Id, 9, Rand(5), May2027).IsSuccess.ShouldBeTrue();
        f.Budget.StageRemoval(f.Proposal.Id, f.Rates.Id, new RemovedChange(ProposalChangeKind.Override, 9, null), May2027).IsSuccess.ShouldBeTrue();
        ProposalChange change = Stage(f, ProposalChangeKind.Override);

        Edit(f, change, new(Month: 9)).IsSuccess.ShouldBeTrue();

        f.Proposal.Changes.ShouldBe([change]);
    }

    // ---- what an edit does besides

    [Test]
    public void AnEditIsAnnouncedAndPreviewsAsIfStagedThatWay()
    {
        Fixture f = NewFixture();
        ProposalChange change = Stage(f, ProposalChangeKind.DatedChange);
        f.Budget.ClearDomainEvents();

        Edit(f, change, new(Month: 7, Amount: Rand(700))).IsSuccess.ShouldBeTrue();

        f.Budget.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<ProposalChangeStagedEvent>();
        PreviewedLine rates = f.Budget.Preview([f.Proposal.Id], May2027).Value.Lines.Single(l => l.Name == "Rates");
        rates.Months.Select(m => m.Amount.Amount).ShouldBe([.. Enumerable.Range(1, 12).Select(m => m >= 7 ? 700m : 1_000m)]);
    }

    private static Result<ProposalChange, BudgetError> Edit(Fixture f, ProposalChange change, ProposalChangeEdit edit) =>
        f.Budget.EditProposalChange(f.Proposal.Id, change.Id, edit, May2027, Members, Tags, Units);

    // A change of each kind: from June or on School, at R800, 10% or 30%, to Rates, or to Service or Water where Rates can't have it
    private static ProposalChange Stage(Fixture f, ProposalChangeKind kind)
    {
        BudgetAggregate budget = f.Budget;
        ProposalId id = f.Proposal.Id;
        LineId rates = f.Rates.Id;

        return (kind switch
        {
            ProposalChangeKind.DatedChange => budget.StageDatedChange(id, rates, 6, Rand(800)),
            ProposalChangeKind.EventAmount => budget.StageEventAmount(id, f.Service.Id, 6, Rand(800), May2027),
            ProposalChangeKind.Override => budget.StageOverride(id, rates, 6, Rand(800), May2027),
            ProposalChangeKind.YearlyChange => budget.StageYearlyChange(id, rates, 6, 10m, null, May2027),
            ProposalChangeKind.SeasonalVariation => budget.StageSeasonalVariation(id, rates, [6, 7], 10m, null, May2027),
            ProposalChangeKind.ConditionalChange => budget.StageConditionalChange(id, rates, f.School.Id, 10m, null),
            ProposalChangeKind.PayersChange => budget.StagePayersChange(id, rates, 6, [new Payer(Ben, 100)], Members),
            ProposalChangeKind.TriggeredPayers => budget.StageTriggeredPayers(id, rates, f.School.Id, [new Payer(Ben, 100)], Members),
            ProposalChangeKind.RentalShareChange => budget.StageRentalShare(id, rates, Cottage, 6, 30m, May2027, Units),
            ProposalChangeKind.TriggeredRentalShare => budget.StageTriggeredRentalShare(id, rates, f.School.Id, Flat, 30m, May2027, Units),
            ProposalChangeKind.PercentageChange =>
                budget.StagePercentage(id, f.Water.Id, Percentage.Create(10m, PercentageBase.OfLine(rates)).Value),
            ProposalChangeKind.NewLine => budget.StageNewLine(
                id,
                new NewLine(f.Rates.CategoryId, "Lessons", LineDirection.Expense, LineType.Fixed, [new Payer(Anna, 100)], Beneficiary.Household, true),
                Members,
                Tags),
            ProposalChangeKind.NewTrigger => budget.StageNewTrigger(id, "Moved", 9, May2027),
            ProposalChangeKind.TriggerChange => budget.StageTriggerChange(id, f.School.Id, "Moved", 9, May2027),
            ProposalChangeKind.Removal => StageRemoval(),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
        }).Value;

        Result<ProposalChange, BudgetError> StageRemoval()
        {
            budget.Override(rates, 9, Rand(5), May2027).IsSuccess.ShouldBeTrue();
            return budget.StageRemoval(id, rates, new RemovedChange(ProposalChangeKind.Override, 9, null), May2027);
        }
    }

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    // Anna pays for everything. Rates plans R1 000 and Water R300, and Service is an event line. School is expected in
    // August and Loan in October, and the proposal is empty
    private static Fixture NewFixture()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        Line rates = AddLine("Rates");
        Line water = AddLine("Water");
        Line service = AddLine("Service", LineType.Event);
        budget.Commit(1, [new LineAmount(rates.Id, Rand(1_000)), new LineAmount(water.Id, Rand(300))], January2027).IsSuccess.ShouldBeTrue();
        Trigger school = budget.AddTrigger("School", 8, May2027).Value;
        Trigger loan = budget.AddTrigger("Loan", 10, May2027).Value;

        return new Fixture(budget, rates, water, service, school, loan, budget.CreateProposal("Try it").Value);

        Line AddLine(string name, LineType type = LineType.Fixed) => budget.AddLine(
            new NewLine(home.Id, name, LineDirection.Expense, type, [new Payer(Anna, 100)], Beneficiary.Household),
            Members,
            Tags).Value;
    }

    private sealed record Fixture(
        BudgetAggregate Budget,
        Line Rates,
        Line Water,
        Line Service,
        Trigger School,
        Trigger Loan,
        Proposal Proposal);
}
