using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget.Entities;

/// <summary>
/// Triggered who-pays changes and triggered rental shares, with the current month pinned to May unless a test says
/// otherwise.
/// </summary>
public sealed class BudgetTriggerEffectTests
{
    private static readonly UserId Anna = UserId.NewId();
    private static readonly UserId Ben = UserId.NewId();
    private static readonly RentalUnitId Flat = RentalUnitId.NewId();
    private static readonly RentalUnitId Cottage = RentalUnitId.NewId();
    private static readonly DateOnly May2027 = new(2027, 5, 1);
    private static readonly DateOnly August2027 = new(2027, 8, 1);
    private static readonly IReadOnlySet<UserId> Members = new HashSet<UserId> { Anna, Ben };
    private static readonly IReadOnlySet<RentalUnitId> Units = new HashSet<RentalUnitId> { Flat, Cottage };
    private static readonly Payer[] AnnaAlone = [new(Anna, 100)];
    private static readonly Payer[] BenAlone = [new(Ben, 100)];
    private static readonly Payer[] ThirtySeventy = [new(Anna, 30), new(Ben, 70)];

    [Test]
    public void ATriggeredSplitStartsInItsTriggersMonth()
    {
        (BudgetAggregate budget, Line help) = BudgetWithLine();
        Trigger june = budget.AddTrigger("Helper starts", 6, May2027).Value;

        Result<TriggeredPayerChange, BudgetError> added = budget.AddTriggeredPayers(help.Id, june.Id, ThirtySeventy, May2027, Members);

        ItShouldKeepTheChange();
        ItShouldKeepTheOldSplitBeforeTheMonth();
        ItShouldSplitFromTheMonth();
        ItShouldAnnounceIt();

        void ItShouldKeepTheChange() => added.Value.ShouldSatisfyAllConditions(
            c => c.TriggerId.ShouldBe(june.Id),
            c => c.Payers.ShouldBe(ThirtySeventy, ignoreOrder: true),
            _ => help.TriggeredPayerChanges.ShouldHaveSingleItem());

        void ItShouldKeepTheOldSplitBeforeTheMonth() => Enumerable.Range(1, 5)
            .ShouldAllBe(m => help.PayersFor(m, budget.TriggerMonths).SequenceEqual(AnnaAlone));

        void ItShouldSplitFromTheMonth() => Enumerable.Range(6, 7)
            .ShouldAllBe(m => help.PayersFor(m, budget.TriggerMonths).Count == 2
                && help.PayersFor(m, budget.TriggerMonths).Single(p => p.UserId == Anna).Percent == 30);

        void ItShouldAnnounceIt() => budget.DomainEvents.OfType<LineTriggeredPayersAddedEvent>().ShouldHaveSingleItem()
            .ShouldSatisfyAllConditions(
                e => e.LineId.ShouldBe(help.Id),
                e => e.EffectId.ShouldBe(added.Value.Id),
                e => e.TriggerId.ShouldBe(june.Id));
    }

    [Test]
    public void ALatestStartWinsBetweenDatedAndTriggeredSplits()
    {
        (BudgetAggregate budget, Line help) = BudgetWithLine();
        Trigger june = budget.AddTrigger("Helper starts", 6, May2027).Value;
        budget.SetPayers(help.Id, 5, BenAlone, May2027, Members);
        budget.AddTriggeredPayers(help.Id, june.Id, ThirtySeventy, May2027, Members);
        budget.SetPayers(help.Id, 9, AnnaAlone, May2027, Members);

        IReadOnlyList<Payer> Of(int month) => help.PayersFor(month, budget.TriggerMonths);

        Of(4).ShouldBe(AnnaAlone);
        Of(5).ShouldBe(BenAlone);
        Of(6).Count.ShouldBe(2);
        Of(8).Count.ShouldBe(2);
        Of(9).ShouldBe(AnnaAlone);
    }

    [Test]
    public void ATriggeredSplitBeatsADatedOneStartingInTheSameMonth()
    {
        (BudgetAggregate budget, Line help) = BudgetWithLine();
        Trigger june = budget.AddTrigger("Helper starts", 6, May2027).Value;
        budget.SetPayers(help.Id, 6, BenAlone, May2027, Members);
        budget.AddTriggeredPayers(help.Id, june.Id, ThirtySeventy, May2027, Members);

        help.PayersFor(6, budget.TriggerMonths).Count.ShouldBe(2);

        // Whichever was added first
        (budget, help) = BudgetWithLine();
        june = budget.AddTrigger("Helper starts", 6, May2027).Value;
        budget.AddTriggeredPayers(help.Id, june.Id, ThirtySeventy, May2027, Members);
        budget.SetPayers(help.Id, 6, BenAlone, May2027, Members);

        help.PayersFor(6, budget.TriggerMonths).Count.ShouldBe(2);
    }

    [Test]
    public void OfTwoTriggeredSplitsInTheSameMonthTheOneAddedLaterWins()
    {
        (BudgetAggregate budget, Line help) = BudgetWithLine();
        Trigger first = budget.AddTrigger("First", 6, May2027).Value;
        Trigger second = budget.AddTrigger("Second", 6, May2027).Value;
        budget.AddTriggeredPayers(help.Id, first.Id, BenAlone, May2027, Members);
        budget.AddTriggeredPayers(help.Id, second.Id, ThirtySeventy, May2027, Members);

        help.PayersFor(6, budget.TriggerMonths).Count.ShouldBe(2);
    }

    [Test]
    public void MovingATriggerMovesTheSplitFromTheNewMonth()
    {
        (BudgetAggregate budget, Line help) = BudgetWithLine();
        Trigger june = budget.AddTrigger("Helper starts", 6, May2027).Value;
        budget.AddTriggeredPayers(help.Id, june.Id, ThirtySeventy, May2027, Members);

        budget.UpdateTrigger(june.Id, null, 8, May2027);

        Enumerable.Range(1, 7).ShouldAllBe(m => help.PayersFor(m, budget.TriggerMonths).SequenceEqual(AnnaAlone));
        Enumerable.Range(8, 5).ShouldAllBe(m => help.PayersFor(m, budget.TriggerMonths).Count == 2);
        help.KeptPayers.ShouldBeEmpty();
    }

    [Test]
    public void MonthsBeforeTheCurrentOneKeepWhoPaidWhenATriggerMoves()
    {
        (BudgetAggregate budget, Line help) = BudgetWithLine();
        Trigger june = budget.AddTrigger("Helper starts", 6, May2027).Value;
        budget.AddTriggeredPayers(help.Id, june.Id, ThirtySeventy, May2027, Members);

        // It is August, and the trigger hasn't happened after all: it moves to October
        budget.UpdateTrigger(june.Id, null, 10, August2027);

        IReadOnlyList<Payer> Of(int month) => help.PayersFor(month, budget.TriggerMonths);

        Of(5).ShouldBe(AnnaAlone);
        Of(6).Count.ShouldBe(2);
        Of(7).Count.ShouldBe(2);
        Of(8).ShouldBe(AnnaAlone);
        Of(9).ShouldBe(AnnaAlone);
        Of(10).Count.ShouldBe(2);
        Of(12).Count.ShouldBe(2);
    }

    [Test]
    public void MonthsBeforeTheCurrentOneKeepWhoPaidWhenAnEffectIsRemoved()
    {
        (BudgetAggregate budget, Line help) = BudgetWithLine();
        Trigger june = budget.AddTrigger("Helper starts", 6, May2027).Value;
        TriggeredPayerChange effect = budget.AddTriggeredPayers(help.Id, june.Id, ThirtySeventy, May2027, Members).Value;

        UnitResult<BudgetError> removed = budget.RemoveTriggeredPayers(help.Id, effect.Id, August2027);

        removed.IsSuccess.ShouldBeTrue();
        help.TriggeredPayerChanges.ShouldBeEmpty();
        help.PayersFor(6, budget.TriggerMonths).Count.ShouldBe(2);
        help.PayersFor(7, budget.TriggerMonths).Count.ShouldBe(2);
        help.PayersFor(8, budget.TriggerMonths).ShouldBe(AnnaAlone);
        help.PayersFor(12, budget.TriggerMonths).ShouldBe(AnnaAlone);
        budget.DomainEvents.OfType<LineTriggeredPayersRemovedEvent>().ShouldHaveSingleItem();
    }

    [Test]
    public void AnEffectAddedToATriggerThatIsAlreadyPastChangesNothingBeforeTheCurrentMonth()
    {
        (BudgetAggregate budget, Line help) = BudgetWithLine();
        Trigger june = budget.AddTrigger("Helper starts", 6, May2027).Value;

        budget.AddTriggeredPayers(help.Id, june.Id, ThirtySeventy, August2027, Members);

        help.PayersFor(6, budget.TriggerMonths).ShouldBe(AnnaAlone);
        help.PayersFor(7, budget.TriggerMonths).ShouldBe(AnnaAlone);
        help.PayersFor(8, budget.TriggerMonths).Count.ShouldBe(2);
    }

    [Test]
    public void ATriggeredShareStartsInItsTriggersMonthAndMovesWithIt()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        Trigger june = budget.AddTrigger("Tenant moves in", 6, May2027).Value;
        budget.SetRentalShare(water.Id, Flat, 5, 10m, May2027, Units);

        Result<TriggeredRentalShare, BudgetError> added = budget.AddTriggeredRentalShare(water.Id, june.Id, Flat, 30m, May2027, Units);
        decimal[] Shares() => [.. Enumerable.Range(1, 12).Select(m => water.RentalShareFor(Flat, m, budget.TriggerMonths))];

        added.IsSuccess.ShouldBeTrue();
        Shares().ShouldBe([0m, 0m, 0m, 0m, 10m, 30m, 30m, 30m, 30m, 30m, 30m, 30m]);

        budget.UpdateTrigger(june.Id, null, 8, May2027);

        Shares().ShouldBe([0m, 0m, 0m, 0m, 10m, 10m, 10m, 30m, 30m, 30m, 30m, 30m]);
        budget.DomainEvents.OfType<LineTriggeredRentalShareAddedEvent>().ShouldHaveSingleItem();
    }

    [Test]
    public void ATriggeredShareBeatsADatedOneInTheSameMonthAndALaterTriggeredShareBeatsAnEarlierOne()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        Trigger first = budget.AddTrigger("First", 6, May2027).Value;
        Trigger second = budget.AddTrigger("Second", 6, May2027).Value;
        budget.SetRentalShare(water.Id, Flat, 6, 10m, May2027, Units);
        budget.AddTriggeredRentalShare(water.Id, first.Id, Flat, 20m, May2027, Units);

        water.RentalShareFor(Flat, 6, budget.TriggerMonths).ShouldBe(20m);

        budget.AddTriggeredRentalShare(water.Id, second.Id, Flat, 40m, May2027, Units);

        water.RentalShareFor(Flat, 6, budget.TriggerMonths).ShouldBe(40m);
    }

    [Test]
    public void MonthsBeforeTheCurrentOneKeepEachUnitsShare()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        Trigger june = budget.AddTrigger("Tenant moves in", 6, May2027).Value;
        TriggeredRentalShare effect = budget.AddTriggeredRentalShare(water.Id, june.Id, Flat, 30m, May2027, Units).Value;

        // The trigger moves from June to October in August
        budget.UpdateTrigger(june.Id, null, 10, August2027);

        decimal[] Shares() => [.. Enumerable.Range(5, 8).Select(m => water.RentalShareFor(Flat, m, budget.TriggerMonths))];

        Shares().ShouldBe([0m, 30m, 30m, 0m, 0m, 30m, 30m, 30m]);

        // And removing the share in August keeps June and July
        budget.RemoveTriggeredRentalShare(water.Id, effect.Id, August2027);

        Shares().ShouldBe([0m, 30m, 30m, 0m, 0m, 0m, 0m, 0m]);
    }

    [Test]
    public void ATriggeredShareThatWouldGiveTheRentalUnitsMoreThanAllOfTheLineIsRefused()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        Trigger october = budget.AddTrigger("Cottage let", 10, May2027).Value;
        budget.SetRentalShare(water.Id, Flat, 5, 60m, May2027, Units);
        budget.ClearDomainEvents();

        Result<TriggeredRentalShare, BudgetError> refused = budget.AddTriggeredRentalShare(water.Id, october.Id, Cottage, 50m, May2027, Units);
        Result<TriggeredRentalShare, BudgetError> allowed = budget.AddTriggeredRentalShare(water.Id, october.Id, Cottage, 40m, May2027, Units);

        refused.Error.ShouldBeOfType<InvalidRentalShareError>();
        allowed.IsSuccess.ShouldBeTrue();
        water.TriggeredRentalShares.ShouldHaveSingleItem();
        budget.DomainEvents.OfType<LineTriggeredRentalShareAddedEvent>().ShouldHaveSingleItem();
    }

    [Test]
    public void ADatedShareThatWouldBreakTheLimitWithATriggeredOneIsRefused()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        Trigger october = budget.AddTrigger("Cottage let", 10, May2027).Value;
        budget.AddTriggeredRentalShare(water.Id, october.Id, Cottage, 50m, May2027, Units);

        Result<RentalShare, BudgetError> refused = budget.SetRentalShare(water.Id, Flat, 5, 60m, May2027, Units);

        refused.Error.ShouldBeOfType<InvalidRentalShareError>();
        water.RentalShares.ShouldBeEmpty();
    }

    [Test]
    public void AMoveThatWouldBreakTheLimitIsRefusedAndChangesNothing()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        Trigger august = budget.AddTrigger("Flat is let out", 8, May2027).Value;
        Trigger october = budget.AddTrigger("Cottage let", 10, May2027).Value;
        budget.SetRentalShare(water.Id, Flat, 5, 60m, May2027, Units);
        budget.AddTriggeredRentalShare(water.Id, august.Id, Flat, 0m, May2027, Units);
        budget.AddTriggeredRentalShare(water.Id, october.Id, Cottage, 100m, May2027, Units);
        budget.ClearDomainEvents();

        // The flat would keep its 60 until December, in October's month the cottage takes all of it
        Result<Trigger, BudgetError> moved = budget.UpdateTrigger(august.Id, "Renamed", 12, May2027);

        moved.Error.ShouldBeOfType<InvalidRentalShareError>();
        august.ExpectedMonth.ShouldBe(8);
        august.Name.ShouldBe("Flat is let out");
        budget.DomainEvents.ShouldBeEmpty();
    }

    [Test]
    public void ATriggerWithAnEffectCantBeRemovedUntilTheEffectIsGone()
    {
        (BudgetAggregate budget, Line help) = BudgetWithLine();
        Trigger june = budget.AddTrigger("Helper starts", 6, May2027).Value;
        TriggeredPayerChange payers = budget.AddTriggeredPayers(help.Id, june.Id, ThirtySeventy, May2027, Members).Value;

        UnitResult<BudgetError> refused = budget.RemoveTrigger(june.Id);
        budget.RemoveTriggeredPayers(help.Id, payers.Id, May2027);
        UnitResult<BudgetError> removed = budget.RemoveTrigger(june.Id);

        refused.Error.ShouldBeOfType<TriggerHasEffectsError>().TriggerId.ShouldBe(june.Id);
        removed.IsSuccess.ShouldBeTrue();
    }

    [Test]
    [Arguments("amount")]
    [Arguments("payers")]
    [Arguments("share")]
    [Arguments("all")]
    public void TheRefusalNamesTheLineOnceForEachKindOfEffect(string kind)
    {
        (BudgetAggregate budget, Line help) = BudgetWithLine();
        Trigger june = budget.AddTrigger("New job", 6, May2027).Value;
        if (kind is "amount" or "all")
        {
            budget.AddConditionalChange(help.Id, june.Id, 10m, null, May2027).IsSuccess.ShouldBeTrue();
        }

        if (kind is "payers" or "all")
        {
            budget.AddTriggeredPayers(help.Id, june.Id, ThirtySeventy, May2027, Members).IsSuccess.ShouldBeTrue();
        }

        if (kind is "share" or "all")
        {
            budget.AddTriggeredRentalShare(help.Id, june.Id, Flat, 30m, May2027, Units).IsSuccess.ShouldBeTrue();
        }

        TriggerHasEffectsError refused = budget.RemoveTrigger(june.Id).Error.ShouldBeOfType<TriggerHasEffectsError>();

        refused.LineNames.ShouldBe(["House help"]);
        refused.ProposalNames.ShouldBeEmpty();
        refused.Code.ShouldBe("Budget.TriggerHasEffects");
        refused.Message.ShouldBe("New job can't be removed yet: changes on House help follow it. Remove those first.");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void ATriggerNothingFollowsIsRemovedWhetherOrNotItHasHappened(bool happened)
    {
        (BudgetAggregate budget, Line _) = BudgetWithLine();
        Trigger june = budget.AddTrigger("New job", 6, May2027).Value;
        if (happened)
        {
            budget.RealizeTrigger(june.Id).IsSuccess.ShouldBeTrue();
        }

        budget.RemoveTrigger(june.Id).IsSuccess.ShouldBeTrue();

        budget.Triggers.ShouldBeEmpty();
    }

    [Test]
    public void ATriggerWithATriggeredShareCantBeRemovedEither()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        Trigger june = budget.AddTrigger("Tenant moves in", 6, May2027).Value;
        TriggeredRentalShare share = budget.AddTriggeredRentalShare(water.Id, june.Id, Flat, 30m, May2027, Units).Value;

        budget.RemoveTrigger(june.Id).Error.ShouldBeOfType<TriggerHasEffectsError>();

        budget.RemoveTriggeredRentalShare(water.Id, share.Id, May2027);

        budget.RemoveTrigger(june.Id).IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void RemovingALineRemovesItsEffects()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        Trigger june = budget.AddTrigger("Tenant moves in", 6, May2027).Value;
        budget.AddTriggeredRentalShare(water.Id, june.Id, Flat, 30m, May2027, Units);
        budget.AddTriggeredPayers(water.Id, june.Id, ThirtySeventy, May2027, Members);

        budget.RemoveLine(water.Id, hasPayments: false, hasFrozenPlannedAmount: false).IsSuccess.ShouldBeTrue();

        budget.Lines.ShouldBeEmpty();
        budget.RemoveTrigger(june.Id).IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void AddingATriggeredSplitIsRefusedForTheReasonsWhoPaysIsRefused()
    {
        (BudgetAggregate budget, Line help) = BudgetWithLine();
        Trigger june = budget.AddTrigger("Helper starts", 6, May2027).Value;

        budget.AddTriggeredPayers(LineId.NewId(), june.Id, ThirtySeventy, May2027, Members).Error.ShouldBeOfType<LineNotFoundError>();
        budget.AddTriggeredPayers(help.Id, TriggerId.NewId(), ThirtySeventy, May2027, Members).Error.ShouldBeOfType<TriggerNotFoundError>();
        budget.AddTriggeredPayers(help.Id, june.Id, [new Payer(Anna, 60)], May2027, Members).Error.ShouldBeOfType<InvalidPayersError>();
        budget.AddTriggeredPayers(help.Id, june.Id, [new Payer(UserId.NewId(), 100)], May2027, Members).Error.ShouldBeOfType<PayerNotAMemberError>();
        help.TriggeredPayerChanges.ShouldBeEmpty();
    }

    [Test]
    public void AddingATriggeredShareIsRefusedForTheReasonsARentalShareIsRefused()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        Category home = budget.Categories.Single();
        Line rent = budget.AddLine(
            new NewLine(home.Id, "Rent", LineDirection.Income, LineType.Fixed, AnnaAlone, Beneficiary.Household),
            Members,
            new HashSet<BeneficiaryTagId>()).Value;
        Trigger june = budget.AddTrigger("Tenant moves in", 6, May2027).Value;

        budget.AddTriggeredRentalShare(LineId.NewId(), june.Id, Flat, 30m, May2027, Units).Error.ShouldBeOfType<LineNotFoundError>();
        budget.AddTriggeredRentalShare(water.Id, TriggerId.NewId(), Flat, 30m, May2027, Units).Error.ShouldBeOfType<TriggerNotFoundError>();
        budget.AddTriggeredRentalShare(water.Id, june.Id, Flat, 101m, May2027, Units).Error.ShouldBeOfType<InvalidRentalShareError>();
        budget.AddTriggeredRentalShare(rent.Id, june.Id, Flat, 30m, May2027, Units).Error.ShouldBeOfType<RentalShareNotExpenseError>();
        budget.AddTriggeredRentalShare(water.Id, june.Id, RentalUnitId.NewId(), 30m, May2027, Units).Error.ShouldBeOfType<RentalUnitNotFoundError>();
        water.TriggeredRentalShares.ShouldBeEmpty();
    }

    [Test]
    public void RemovingAnEffectTheLineDoesntHaveIsRefused()
    {
        (BudgetAggregate budget, Line help) = BudgetWithLine();

        budget.RemoveTriggeredPayers(help.Id, TriggeredPayerChangeId.NewId(), May2027).Error.ShouldBeOfType<TriggerEffectNotFoundError>();
        budget.RemoveTriggeredRentalShare(help.Id, TriggeredRentalShareId.NewId(), May2027).Error.ShouldBeOfType<TriggerEffectNotFoundError>();
        budget.RemoveTriggeredPayers(LineId.NewId(), TriggeredPayerChangeId.NewId(), May2027).Error.ShouldBeOfType<LineNotFoundError>();
        budget.RemoveTriggeredRentalShare(LineId.NewId(), TriggeredRentalShareId.NewId(), May2027).Error.ShouldBeOfType<LineNotFoundError>();
    }

    [Test]
    public void ATriggerThatHasHappenedFoldsItsSplitAndShareIntoNextYear()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        Trigger june = budget.AddTrigger("Tenant moves in", 6, May2027).Value;
        budget.AddTriggeredPayers(water.Id, june.Id, ThirtySeventy, May2027, Members);
        budget.AddTriggeredRentalShare(water.Id, june.Id, Flat, 30m, May2027, Units);

        Line copied = budget.CopyToNextYear([new TriggerChoice(june.Id, Realized: true)]).Value.Lines.Single();

        copied.Payers.ShouldBe(ThirtySeventy, ignoreOrder: true);
        copied.RentalShareFor(Flat, 1, new Dictionary<TriggerId, int>()).ShouldBe(30m);
    }

    [Test]
    public void ATriggerStillExpectedCarriesItsSplitAndShareAndNextYearsBaseExcludesThem()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        Trigger june = budget.AddTrigger("Tenant moves in", 6, May2027).Value;
        budget.AddTriggeredPayers(water.Id, june.Id, ThirtySeventy, May2027, Members);
        budget.AddTriggeredRentalShare(water.Id, june.Id, Flat, 30m, May2027, Units);

        BudgetAggregate next = budget.CopyToNextYear([new TriggerChoice(june.Id, Realized: false)], May2027).Value;
        Line copied = next.Lines.Single();
        Trigger carried = next.Triggers.Single();

        ItShouldCarryTheTrigger();
        ItShouldCarryTheSplitFollowingTheNewTrigger();
        ItShouldCarryTheShareFollowingTheNewTrigger();
        ItShouldStartFromDecembersBaseWithoutThem();
        ItShouldApplyThemFromTheTriggersMonth();

        void ItShouldCarryTheTrigger() => carried.ExpectedMonth.ShouldBe(6);

        void ItShouldCarryTheSplitFollowingTheNewTrigger() => copied.TriggeredPayerChanges.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            c => c.TriggerId.ShouldBe(carried.Id),
            c => c.Payers.ShouldBe(ThirtySeventy, ignoreOrder: true),
            c => c.Id.ShouldNotBe(water.TriggeredPayerChanges.Single().Id));

        void ItShouldCarryTheShareFollowingTheNewTrigger() => copied.TriggeredRentalShares.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            s => s.TriggerId.ShouldBe(carried.Id),
            s => s.RentalUnitId.ShouldBe(Flat),
            s => s.Percent.ShouldBe(30m),
            s => s.Id.ShouldNotBe(water.TriggeredRentalShares.Single().Id));

        void ItShouldStartFromDecembersBaseWithoutThem() => copied.ShouldSatisfyAllConditions(
            l => l.Payers.ShouldBe(AnnaAlone),
            l => l.RentalShareFor(Flat, 1, new Dictionary<TriggerId, int>()).ShouldBe(0m));

        void ItShouldApplyThemFromTheTriggersMonth() => copied.ShouldSatisfyAllConditions(
            l => l.PayersFor(5, next.TriggerMonths).ShouldBe(AnnaAlone),
            l => l.PayersFor(6, next.TriggerMonths).Count.ShouldBe(2),
            l => l.RentalShareFor(Flat, 5, next.TriggerMonths).ShouldBe(0m),
            l => l.RentalShareFor(Flat, 6, next.TriggerMonths).ShouldBe(30m));
    }

    [Test]
    public void AHappenedTriggerLeavesNoTriggerOrEffectsAndFoldsBothKindsIn()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        Trigger june = budget.AddTrigger("Tenant moves in", 6, May2027).Value;
        budget.AddTriggeredPayers(water.Id, june.Id, ThirtySeventy, May2027, Members);
        budget.AddTriggeredRentalShare(water.Id, june.Id, Flat, 30m, May2027, Units);

        BudgetAggregate next = budget.CopyToNextYear([new TriggerChoice(june.Id, Realized: true)]).Value;
        Line copied = next.Lines.Single();

        next.Triggers.ShouldBeEmpty();
        copied.TriggeredPayerChanges.ShouldBeEmpty();
        copied.TriggeredRentalShares.ShouldBeEmpty();
        copied.PayersFor(1, next.TriggerMonths).ShouldBe(ThirtySeventy, ignoreOrder: true);
        copied.RentalShareFor(Flat, 1, next.TriggerMonths).ShouldBe(30m);
    }

    [Test]
    public void AHappenedAndAnExpectedTriggerOnOneLineFoldAndCarryApart()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        Trigger june = budget.AddTrigger("Tenant moves in", 6, May2027).Value;
        Trigger october = budget.AddTrigger("Helper leaves", 10, May2027).Value;
        budget.AddTriggeredPayers(water.Id, june.Id, ThirtySeventy, May2027, Members);
        budget.AddTriggeredPayers(water.Id, october.Id, BenAlone, May2027, Members);
        budget.AddTriggeredRentalShare(water.Id, june.Id, Flat, 30m, May2027, Units);
        budget.AddTriggeredRentalShare(water.Id, october.Id, Flat, 50m, May2027, Units);

        BudgetAggregate next = budget.CopyToNextYear(
            [new TriggerChoice(june.Id, Realized: true), new TriggerChoice(october.Id, Realized: false)],
            May2027).Value;
        Line copied = next.Lines.Single();

        copied.PayersFor(1, next.TriggerMonths).ShouldBe(ThirtySeventy, ignoreOrder: true);
        copied.PayersFor(10, next.TriggerMonths).ShouldBe(BenAlone);
        copied.RentalShareFor(Flat, 9, next.TriggerMonths).ShouldBe(30m);
        copied.RentalShareFor(Flat, 10, next.TriggerMonths).ShouldBe(50m);
    }

    [Test]
    public void AnExpectedTriggerWhoseMonthHasPassedCarriesItsEffectsFromJanuary()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        Trigger march = budget.AddTrigger("Helper starts", 3, new DateOnly(2027, 2, 1)).Value;
        budget.AddTriggeredPayers(water.Id, march.Id, ThirtySeventy, new DateOnly(2027, 2, 1), Members);

        BudgetAggregate next = budget.CopyToNextYear([new TriggerChoice(march.Id, Realized: false)], May2027).Value;

        next.Triggers.Single().ExpectedMonth.ShouldBe(1);
        next.Lines.Single().PayersFor(1, next.TriggerMonths).Count.ShouldBe(2);
    }

    private static (BudgetAggregate Budget, Line Line) BudgetWithLine()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        Line line = budget.AddLine(
            new NewLine(home.Id, "House help", LineDirection.Expense, LineType.Fixed, AnnaAlone, Beneficiary.Household),
            Members,
            new HashSet<BeneficiaryTagId>(),
            Units).Value;
        budget.ClearDomainEvents();
        return (budget, line);
    }
}
