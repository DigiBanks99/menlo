using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget;

/// <summary>
/// The check on the proposal agent's candidates: hard limits, cuts, clashes, the limit of 3, and the bands and nets that
/// come from the preview. The current month is pinned to June, so January to May are frozen.
/// </summary>
public sealed class ProposalCheckTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly UserId Anna = UserId.NewId();
    private static readonly DateOnly January = new(2027, 1, 1);
    private static readonly DateOnly June = new(2027, 6, 1);
    private static readonly HashSet<UserId> Members = [Wilma, Anna];

    [Test]
    public void ACutOnALineThatCanBeCutIsAcceptedWithTheNetsFromThePreview()
    {
        Home home = SetUp();
        ProposalCheck check = home.Check();

        CheckedCandidate candidate = check.Cut(home.Food.Id, 6, Rand(5000), "Food has room.").Value;

        candidate.Kind.ShouldBe(CandidateKind.Cut);
        candidate.Line.PlannedBefore.ShouldBe(6000m);
        candidate.Line.PlannedAfter.ShouldBe(5000m);
        candidate.Steps.ShouldHaveSingleItem().Month.ShouldBe(6);
        NetOutcome wilma = candidate.Nets.Single(n => n.MemberId == Wilma);
        wilma.Planned[4].ShouldBe(-1000m);
        wilma.Planned[5].ShouldBe(0m);
        wilma.FirstNegativeMonth.ShouldBeNull();
        candidate.Nets.Single(n => n.MemberId == Anna).Planned[5].ShouldBe(0m);
        candidate.Nets.Single(n => n.MemberId is null).Planned[5].ShouldBe(0m);
        candidate.KeepsEveryNetAboveZero.ShouldBeTrue();
        home.Budget.Proposals.ShouldBeEmpty();
        home.Budget.Lines.Single(l => l.Id == home.Food.Id).PlannedAmounts.Single(p => p.Month == 6).Amount.Amount.ShouldBe(6000m);
    }

    [Test]
    public void ACutThatLeavesANetBelowZeroSaysWhenAndForWhom()
    {
        Home home = SetUp();

        CheckedCandidate candidate = home.Check().Cut(home.Food.Id, 8, Rand(5500), "A little room.").Value;

        candidate.KeepsEveryNetAboveZero.ShouldBeFalse();
        candidate.Nets.Single(n => n.MemberId == Wilma).FirstNegativeMonth.ShouldBe(6);
        candidate.Nets.Single(n => n.MemberId is null).FirstNegativeMonth.ShouldBe(6);
        candidate.Nets.Single(n => n.MemberId == Anna).FirstNegativeMonth.ShouldBeNull();
    }

    [Test]
    public void TheBandsComeFromWhatIsBeingPaidAgainstThePlanBeforeAndAfter()
    {
        Home home = SetUp();
        ProposalCheck check = home.Check(Actuals(Spend(3, home.Food, 4000), Spend(4, home.Food, 4000), Spend(5, home.Food, 4000)));

        LineOutcome line = check.Cut(home.Food.Id, 6, Rand(4000), "Paid R4 000.").Value.Line;

        line.BandBefore.ShouldBe(VarianceBand.Better);
        line.BandAfter.ShouldBe(VarianceBand.OnPlan);
    }

    [Test]
    public void AFollowNeedsNoShortfallAndDoesNotNeedTheLineMarkedCanBeCut()
    {
        Home home = SetUp();
        ProposalCheck check = home.Check(Actuals(Spend(5, home.Insurance, 3200)));

        CheckedCandidate candidate = check.Follow(home.Insurance.Id, 6, "Paid R3 200.").Value;

        candidate.Kind.ShouldBe(CandidateKind.Follow);
        candidate.Line.PlannedAfter.ShouldBe(3200m);
        candidate.Nets.Single(n => n.MemberId == Wilma).Planned[5].ShouldBe(-700m);
    }

    [Test]
    public void AFollowPlansWhatTheLineIsBeingPaidEvenWhenThatIsMoreAndTheLineCannotBeCut()
    {
        Home home = SetUp();
        ProposalCheck check = home.Check(Actuals(Spend(5, home.Insurance, 4000)));

        CheckedCandidate candidate = check.Follow(home.Insurance.Id, 6, "Paid R4 000.").Value;

        candidate.Line.PlannedBefore.ShouldBe(3500m);
        candidate.Line.PlannedAfter.ShouldBe(4000m);
        candidate.Steps.ShouldHaveSingleItem().Amount.Amount.ShouldBe(4000m);
    }

    [Test]
    public void AFollowNeverPlansALineBelowWhatItIsBeingPaid()
    {
        Home home = SetUp();
        ProposalCheck check = home.Check(Actuals(Spend(3, home.Food, 7000), Spend(4, home.Food, 7000), Spend(5, home.Food, 7000)));

        CheckedCandidate candidate = check.Follow(home.Food.Id, 6, "Paid R7 000.").Value;

        candidate.Line.PlannedAfter.ShouldBeGreaterThanOrEqualTo(7000m);
    }

    [Test]
    public void AFollowOnALineWithNothingPaidIsRefused()
    {
        Home home = SetUp();

        Refusal(home.Check().Follow(home.Food.Id, 6, "Nothing recorded."), RefusalReason.NothingBeingPaid);
    }

    [Test]
    public void APauseIsADatedChangeDownAndBackAndTheNetsShowIt()
    {
        Home home = SetUp();

        CheckedCandidate candidate = home.Check().Pause(home.Subscriptions.Id, 6, 9, "Not used in winter.").Value;

        candidate.Kind.ShouldBe(CandidateKind.Pause);
        candidate.Steps.Select(s => (s.Month, s.Amount.Amount)).ShouldBe([(6, 0m), (9, 1500m)]);
        NetOutcome household = candidate.Nets.Single(n => n.MemberId is null);
        household.Planned.Skip(5).Take(3).ShouldAllBe(n => n == 500m);
        household.Planned[8].ShouldBe(-1000m);
        household.FirstNegativeMonth.ShouldBe(9);
    }

    [Test]
    public void AnIncomeLineIsRefused()
    {
        Home home = SetUp();

        Refusal(home.Check().Follow(home.Gift.Id, 6, "Gifts."), RefusalReason.IncomeLine);
    }

    [Test]
    public void APayslipLineAndNetPayAreRefused()
    {
        Home home = SetUp();
        Line netPay = home.Budget.Lines.Single(l => l.Id == home.Payslip.NetPayLineId);

        Refusal(home.Check().Follow(home.Tax.Id, 6, "Tax."), RefusalReason.PayslipLine);
        Refusal(home.Check().Follow(netPay.Id, 6, "Net pay."), RefusalReason.PayslipLine);
    }

    [Test]
    public void ALineThatTakesARentalShareIsRefused()
    {
        Home home = SetUp();

        Refusal(home.Check().Cut(home.Water.Id, 6, Rand(100), "Water."), RefusalReason.RentalShareLine);
    }

    [Test]
    public void AUtilityRecoveryLineIsRefused()
    {
        Home home = SetUp();

        Refusal(home.Check().Follow(home.Recovery.Id, 6, "Recovery."), RefusalReason.UtilityRecoveryLine);
    }

    [Test]
    public void AFrozenMonthIsRefused()
    {
        Home home = SetUp();

        Refusal(home.Check().Cut(home.Food.Id, 5, Rand(5000), "Too late."), RefusalReason.FrozenMonth);
        Refusal(home.Check().Pause(home.Subscriptions.Id, 3, 7, "Back."), RefusalReason.FrozenMonth);
    }

    [Test]
    public void APastYearHasNoMonthToChange()
    {
        Home home = SetUp();
        ProposalCheck check = new(home.Budget, new DateOnly(2028, 3, 1), MemberActuals.None, home.Names);

        Refusal(check.Follow(home.Food.Id, 12, "Late."), RefusalReason.FrozenMonth);
    }

    [Test]
    public void ACutOnALineNotMarkedCanBeCutIsRefused()
    {
        Home home = SetUp();

        Refusal(home.Check().Cut(home.Insurance.Id, 6, Rand(3000), "Insurance."), RefusalReason.NotMarkedCanBeCut);
        Refusal(home.Check().Pause(home.Insurance.Id, 6, 8, "Insurance."), RefusalReason.NotMarkedCanBeCut);
    }

    [Test]
    public void ACutIsRefusedWhenNoNetIsBelowZero()
    {
        Home home = SetUp(income: 13_000);

        Refusal(home.Check().Cut(home.Food.Id, 6, Rand(5000), "Surplus."), RefusalReason.NoNetBelowZero);
    }

    [Test]
    public void ACutIsRefusedOnceAnAcceptedCandidateHasPutEveryNetAtOrAboveZero()
    {
        Home home = SetUp();
        ProposalCheck check = home.Check();
        check.Cut(home.Food.Id, 6, Rand(5000), "Food has room.").IsSuccess.ShouldBeTrue();

        Refusal(check.Cut(home.Subscriptions.Id, 6, Rand(500), "More."), RefusalReason.NoNetBelowZero);
    }

    [Test]
    public void ACandidateOnALineAnAcceptedOneChangesInTheSameMonthsClashes()
    {
        Home home = SetUp();
        ProposalCheck check = home.Check();
        check.Cut(home.Food.Id, 6, Rand(5800), "Food has room.").IsSuccess.ShouldBeTrue();

        CandidateRefusal refusal = Refusal(check.Cut(home.Food.Id, 8, Rand(5000), "More food."), RefusalReason.ClashesWithCandidate);

        refusal.Message.ShouldContain("Candidate 1");
        refusal.Message.ShouldContain("Food");
        check.Accepted.Count.ShouldBe(1);
    }

    [Test]
    public void ALaterCandidateOnAnotherLineBuildsOnTheAcceptedOnes()
    {
        Home home = SetUp();
        ProposalCheck check = home.Check();
        check.Cut(home.Food.Id, 6, Rand(5500), "Food has room.").IsSuccess.ShouldBeTrue();

        CheckedCandidate second = check.Cut(home.Subscriptions.Id, 6, Rand(1000), "Fewer subscriptions.").Value;

        second.Nets.Single(n => n.MemberId is null).Planned[5].ShouldBe(0m);
        second.KeepsEveryNetAboveZero.ShouldBeTrue();
        second.Number.ShouldBe(2);
    }

    [Test]
    public void TheFourthCandidateIsRefusedAndEachNeedsAReason()
    {
        Home home = SetUp();
        ProposalCheck check = home.Check(Actuals(Spend(5, home.Insurance, 3400)));
        Refusal(check.Cut(home.Food.Id, 6, Rand(5900), " "), RefusalReason.ReasonRequired);
        Refusal(check.Cut(home.Food.Id, 6, Rand(5900), null), RefusalReason.ReasonRequired);
        Refusal(check.Cut(home.Food.Id, 6, Rand(5900), new string('x', Proposal.MaxReasonLength + 1)), RefusalReason.ReasonRequired);

        check.Cut(home.Food.Id, 6, Rand(5900), "One.").IsSuccess.ShouldBeTrue();
        check.Cut(home.Subscriptions.Id, 6, Rand(1400), "Two.").IsSuccess.ShouldBeTrue();
        check.Follow(home.Insurance.Id, 6, "Three.").IsSuccess.ShouldBeTrue();

        Refusal(check.Follow(home.Insurance.Id, 9, "Four."), RefusalReason.TooManyCandidates);
        check.Accepted.Count.ShouldBe(ProposalCheck.MaxCandidates);
    }

    [Test]
    public void AnUnknownLineOrMonthIsRefused()
    {
        Home home = SetUp();

        Refusal(home.Check().Cut(LineId.NewId(), 6, Rand(10), "Gone."), RefusalReason.UnknownLine);
        Refusal(home.Check().Cut(home.Food.Id, 0, Rand(10), "Month."), RefusalReason.UnknownMonth);
        Refusal(home.Check().Cut(home.Food.Id, 13, Rand(10), "Month."), RefusalReason.UnknownMonth);
        Refusal(home.Check().Pause(home.Subscriptions.Id, 8, 8, "Pause."), RefusalReason.UnknownMonth);
        Refusal(home.Check().Pause(home.Subscriptions.Id, 8, 13, "Pause."), RefusalReason.UnknownMonth);
    }

    [Test]
    public void ACutThatPlansMoreOrNothingNewIsRefused()
    {
        Home home = SetUp();

        Refusal(home.Check().Cut(home.Food.Id, 6, Rand(6000), "Same."), RefusalReason.NothingToChange);
        Refusal(home.Check().Cut(home.Food.Id, 6, Rand(7000), "More."), RefusalReason.NothingToChange);
        Refusal(home.Check(Actuals(Spend(5, home.Food, 6000))).Follow(home.Food.Id, 6, "Same."), RefusalReason.NothingToChange);
        Refusal(home.Check().Cut(home.Food.Id, 6, Rand(-1), "Negative."), RefusalReason.InvalidAmount);
    }

    [Test]
    public void AnEventLineIsRefusedBecauseItHasNoBaseline()
    {
        Home home = SetUp();

        Refusal(home.Check().Cut(home.Trip.Id, 12, Rand(100), "Trip."), RefusalReason.EventLine);
    }

    [Test]
    public void AChangeAnOverrideWinsOverIsRefusedAsDoingNothing()
    {
        Home home = SetUp();
        home.Budget.Override(home.Food.Id, 6, Rand(6000), June);

        Refusal(home.Check().Cut(home.Food.Id, 6, Rand(5000), "Override wins."), RefusalReason.NothingToChange);
    }

    [Test]
    public void AChangeOfWhoPaysIsAcceptedWithTheNetsFromThePreviewAndNoAmountChanges()
    {
        Home home = SetUp();

        CheckedCandidate candidate = home.Check().ChangePayers(home.Food.Id, 6, [new Payer(Wilma, 50), new Payer(Anna, 50)], "Share the food.").Value;

        candidate.Kind.ShouldBe(CandidateKind.WhoPays);
        candidate.Steps.ShouldBeEmpty();
        candidate.Line.PlannedBefore.ShouldBe(6000m);
        candidate.Line.PlannedAfter.ShouldBe(6000m);
        candidate.PayersBefore!.Select(p => (p.Name, p.Percent)).ShouldBe([("Wilma", 100)]);
        candidate.PayersAfter!.Select(p => (p.Name, p.Percent)).ShouldBe([("Wilma", 50), ("Anna", 50)]);
        candidate.Nets.Single(n => n.MemberId == Wilma).Planned[5].ShouldBe(2000m);
        candidate.Nets.Single(n => n.MemberId == Wilma).FirstNegativeMonth.ShouldBeNull();
        candidate.Nets.Single(n => n.MemberId == Anna).Planned[5].ShouldBe(-3000m);
        candidate.Nets.Single(n => n.MemberId == Anna).FirstNegativeMonth.ShouldBe(6);
        candidate.Nets.Single(n => n.MemberId is null).Planned[5].ShouldBe(-1000m);
        home.Budget.Proposals.ShouldBeEmpty();
    }

    [Test]
    public void AChangeOfWhoPaysIsRefusedUnlessTheSharesAddUpToOneHundredAmongMembers()
    {
        Home home = SetUp();
        UserId stranger = UserId.NewId();

        Refusal(home.Check().ChangePayers(home.Food.Id, 6, [new Payer(Wilma, 50), new Payer(Anna, 40)], "Short."), RefusalReason.InvalidPayers);
        Refusal(home.Check().ChangePayers(home.Food.Id, 6, [new Payer(Wilma, 60), new Payer(Anna, 60)], "Over."), RefusalReason.InvalidPayers);
        Refusal(home.Check().ChangePayers(home.Food.Id, 6, [new Payer(Wilma, 100), new Payer(Wilma, 0)], "Repeat."), RefusalReason.InvalidPayers);
        Refusal(home.Check().ChangePayers(home.Food.Id, 6, [], "None."), RefusalReason.InvalidPayers);
        Refusal(home.Check().ChangePayers(home.Food.Id, 6, [new Payer(Wilma, 50), new Payer(stranger, 50)], "Stranger."), RefusalReason.UnknownMember);
    }

    [Test]
    public void AChangeOfWhoPaysKeepsTheHardLimitsFrozenMonthsAndDoingNothing()
    {
        Home home = SetUp();
        IReadOnlyList<Payer> split = [new Payer(Wilma, 50), new Payer(Anna, 50)];

        Refusal(home.Check().ChangePayers(home.Gift.Id, 6, split, "Income."), RefusalReason.IncomeLine);
        Refusal(home.Check().ChangePayers(home.Tax.Id, 6, split, "Payslip."), RefusalReason.PayslipLine);
        Refusal(home.Check().ChangePayers(home.Recovery.Id, 6, split, "Recovery."), RefusalReason.UtilityRecoveryLine);
        Refusal(home.Check().ChangePayers(home.Food.Id, 5, split, "Frozen."), RefusalReason.FrozenMonth);
        Refusal(home.Check().ChangePayers(home.Food.Id, 13, split, "No month."), RefusalReason.UnknownMonth);
        Refusal(home.Check().ChangePayers(home.Food.Id, 6, [new Payer(Wilma, 100)], "Same."), RefusalReason.NothingToChange);
        Refusal(home.Check().ChangePayers(home.Food.Id, 6, split, " "), RefusalReason.ReasonRequired);
        home.Check().ChangePayers(home.Trip.Id, 6, split, "An event line has payers too.").IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void AChangeOfWhoPaysClashesWithOneAcceptedInTheSameMonthAndCountsTowardsTheLimit()
    {
        Home home = SetUp();
        ProposalCheck check = home.Check(Actuals(Spend(5, home.Food, 5000)));

        check.ChangePayers(home.Food.Id, 6, [new Payer(Wilma, 50), new Payer(Anna, 50)], "One.").IsSuccess.ShouldBeTrue();
        Refusal(check.ChangePayers(home.Food.Id, 6, [new Payer(Anna, 100)], "Clash."), RefusalReason.ClashesWithCandidate);
        check.Follow(home.Food.Id, 6, "A dated change of amounts doesn't clash with who pays.").IsSuccess.ShouldBeTrue();
        check.ChangePayers(home.Subscriptions.Id, 8, [new Payer(Anna, 100)], "Three.").IsSuccess.ShouldBeTrue();
        Refusal(check.ChangePayers(home.Insurance.Id, 10, [new Payer(Anna, 100)], "Four."), RefusalReason.TooManyCandidates);
    }

    [Test]
    public void MovingMoneyWorksOutTheNewSplitAndRefusesWhatCantMove()
    {
        Home home = SetUp();
        ProposalCheck check = home.Check();
        check.ChangePayers(home.Food.Id, 6, [new Payer(Wilma, 70), new Payer(Anna, 30)], "Start.").IsSuccess.ShouldBeTrue();

        CheckedCandidate moved = check.MoveMoney(home.Subscriptions.Id, 8, Wilma, Anna, 20, "Anna takes some.").Value;

        moved.Kind.ShouldBe(CandidateKind.MoveMoney);
        moved.PayersBefore!.Select(p => (p.Name, p.Percent)).ShouldBe([("Wilma", 100)]);
        moved.PayersAfter!.Select(p => (p.Name, p.Percent)).ShouldBe([("Wilma", 80), ("Anna", 20)]);
        Refusal(check.MoveMoney(home.Food.Id, 9, Wilma, Anna, 10, "Food was changed already."), RefusalReason.ClashesWithCandidate);
        Refusal(home.Check().MoveMoney(home.Food.Id, 9, Wilma, Anna, 101, "Too much."), RefusalReason.InvalidPayers);
        Refusal(home.Check().MoveMoney(home.Food.Id, 9, Wilma, Wilma, 10, "Self."), RefusalReason.NothingToChange);
        Refusal(home.Check().MoveMoney(home.Food.Id, 6, Anna, Wilma, 10, "Anna pays nothing."), RefusalReason.InvalidPayers);
        Refusal(home.Check().MoveMoney(home.Food.Id, 6, Wilma, UserId.NewId(), 10, "Stranger."), RefusalReason.UnknownMember);
    }

    [Test]
    public void MovingAllOfAShareHandsTheLineOver()
    {
        Home home = SetUp();

        CheckedCandidate moved = home.Check().MoveMoney(home.Food.Id, 6, Wilma, Anna, 100, "Anna pays it all.").Value;

        moved.PayersAfter!.Select(p => (p.Name, p.Percent)).ShouldBe([("Anna", 100)]);
        moved.Nets.Single(n => n.MemberId == Wilma).Planned[5].ShouldBe(5000m);
    }

    private static CandidateRefusal Refusal(CSharpFunctionalExtensions.Result<CheckedCandidate, CandidateRefusal> result, RefusalReason reason)
    {
        result.IsFailure.ShouldBeTrue();
        result.Error.Reason.ShouldBe(reason);
        result.Error.Message.ShouldNotBeNullOrWhiteSpace();
        return result.Error;
    }

    private static ActualSplit Spend(int month, Line line, decimal amount) =>
        new(PaymentKind.ExpensePayment, month, line.Id, null, amount);

    private static MemberActuals Actuals(params ActualSplit[] splits) =>
        MemberActuals.From(splits.Select(split => new MemberSplit(Wilma, split)));

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static Home SetUp(decimal income = 10_000m)
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category household = budget.AddCategory("Household", null).Value;
        Category pantry = budget.AddCategory("Pantry", household.Id).Value;
        Category pay = budget.AddCategory("Pay", null).Value;
        RentalUnitId cottage = RentalUnitId.NewId();

        Line Add(Category category, string name, LineDirection direction, LineType type, bool canBeCut = false, RentalUnitId? unit = null) => budget.AddLine(
            new NewLine(category.Id, name, direction, type, [new Payer(Wilma, 100)], Beneficiary.Household, canBeCut, unit),
            Members,
            new HashSet<BeneficiaryTagId>(),
            new HashSet<RentalUnitId> { cottage }).Value;

        Payslip payslip = budget.AddPayslip("Wilma", Wilma, Members).Value;
        Line earning = budget.AddLine(
            new NewLine(
                pay.Id,
                "Salary",
                LineDirection.Income,
                LineType.Fixed,
                [new Payer(Wilma, 100)],
                Beneficiary.ForMember(Wilma),
                TakesPayments: false,
                PayslipId: payslip.Id,
                PayslipKind: PayslipKind.Earning),
            Members,
            new HashSet<BeneficiaryTagId>()).Value;
        Line tax = budget.AddLine(
            new NewLine(
                pay.Id,
                "Tax",
                LineDirection.Expense,
                LineType.Fixed,
                [new Payer(Wilma, 100)],
                Beneficiary.ForMember(Wilma),
                TakesPayments: false,
                PayslipId: payslip.Id,
                PayslipKind: PayslipKind.Tax),
            Members,
            new HashSet<BeneficiaryTagId>()).Value;
        Line food = Add(pantry, "Food", LineDirection.Expense, LineType.Variable, canBeCut: true);
        Line subscriptions = Add(pantry, "Subscriptions", LineDirection.Expense, LineType.Fixed, canBeCut: true);
        Line insurance = Add(pantry, "Insurance", LineDirection.Expense, LineType.Fixed);
        Line water = Add(pantry, "Water", LineDirection.Expense, LineType.Variable, canBeCut: true);
        Line trip = Add(pantry, "Trip", LineDirection.Expense, LineType.Event, canBeCut: true);
        Line gift = Add(pay, "Gifts", LineDirection.Income, LineType.Fixed);
        Line recovery = Add(pay, "Cottage recovery", LineDirection.Income, LineType.Fixed, unit: cottage);

        budget.Commit(
            1,
            [
                new LineAmount(earning.Id, Rand(income)),
                new LineAmount(tax.Id, Rand(0)),
                new LineAmount(food.Id, Rand(6000)),
                new LineAmount(subscriptions.Id, Rand(1500)),
                new LineAmount(insurance.Id, Rand(3500)),
                new LineAmount(water.Id, Rand(0)),
                new LineAmount(gift.Id, Rand(0)),
                new LineAmount(recovery.Id, Rand(0))
            ],
            January);
        budget.SetRentalShare(water.Id, cottage, 1, 30m, January, new HashSet<RentalUnitId> { cottage });
        budget.SetEventAmount(trip.Id, 12, Rand(0), January);

        return new Home(budget, payslip, tax, food, subscriptions, insurance, water, trip, gift, recovery);
    }

    private sealed record Home(
        BudgetAggregate Budget,
        Payslip Payslip,
        Line Tax,
        Line Food,
        Line Subscriptions,
        Line Insurance,
        Line Water,
        Line Trip,
        Line Gift,
        Line Recovery)
    {
        public IReadOnlyDictionary<UserId, string> Names { get; } = new Dictionary<UserId, string> { [Wilma] = "Wilma", [Anna] = "Anna" };

        public ProposalCheck Check(MemberActuals? actuals = null) => new(Budget, June, actuals ?? MemberActuals.None, Names);
    }
}
