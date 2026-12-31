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
/// A payslip whose pay is worked out from an hourly rate. Its tax is 25% of the gross.
/// </summary>
public sealed class BudgetHourlyTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly DateOnly January = new(2027, 1, 1);
    private static readonly DateOnly May = new(2027, 5, 1);

    [Test]
    [Arguments(400, 32_000, 8_000, 24_000)]
    [Arguments(420, 33_600, 8_400, 25_200)]
    public void ThePayTheTaxAndTheNetPayFollowTheRate(int rate, int pay, int tax, int netPay)
    {
        Fixture f = NewFixture();

        SetUp(f, rate);

        Planned(f.Pay).ShouldAllBe(amount => amount == pay);
        Planned(f.Tax).ShouldAllBe(amount => amount == tax);
        Planned(f.NetPay).ShouldAllBe(amount => amount == netPay);
        f.Budget.DomainEvents.OfType<PayslipHourlyPaySetUpEvent>().ShouldHaveSingleItem();
    }

    [Test]
    public void OtherHoursChangeOnlyTheirOwnMonthAndNoHoursPayNothing()
    {
        Fixture f = NewFixture();
        SetUp(f);

        SetHours(f, January, (3, 64m), (4, 0m)).IsSuccess.ShouldBeTrue();

        Planned(f.Pay).ShouldBe([32_000m, 32_000m, 25_600m, 0m, .. Enumerable.Repeat(32_000m, 8)]);
        Planned(f.Tax)[2..4].ShouldBe([6_400m, 0m]);
        Planned(f.NetPay)[2..4].ShouldBe([19_200m, 0m]);
        f.Budget.DomainEvents.OfType<PayslipHoursChangedEvent>().ShouldHaveSingleItem();
    }

    [Test]
    public void HoursWithDecimalsRoundToTheCent()
    {
        Fixture f = NewFixture();
        f.Budget.SetUpHourlyPay(f.Payslip.Id, new HourlySetup(On(f.Pay), new HourlyRate(0, Rand(333.33m)), 7.25m), January).IsSuccess.ShouldBeTrue();

        SetHours(f, January, (2, 0.5m)).IsSuccess.ShouldBeTrue();

        // 2 416.6425 and 166.665
        Planned(f.Pay)[..2].ShouldBe([2_416.64m, 166.67m]);
    }

    [Test]
    [Arguments("-0.01")]
    [Arguments("744.01")]
    [Arguments("80.125")]
    public void HoursThatAreNotAllowedAreRefusedAndNothingChanges(string text)
    {
        decimal hours = decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
        Fixture f = NewFixture();
        f.Budget.SetUpHourlyPay(f.Payslip.Id, new HourlySetup(On(f.Pay), new HourlyRate(0, Rand(400m)), hours), January)
            .Error.ShouldBeOfType<InvalidHourlyPayError>().Part.ShouldBe(HourlyPayPart.Hours);
        f.Payslip.Pay.ShouldBeNull();
        SetUp(f);

        SetHours(f, January, (2, 10m), (3, hours)).Error.ShouldBeOfType<InvalidHourlyPayError>().Part.ShouldBe(HourlyPayPart.Hours);
        SetHours(f, January, (13, 10m)).Error.ShouldBeOfType<InvalidMonthError>().Month.ShouldBe(13);
        SetHours(f, January, (0, 10m)).Error.ShouldBeOfType<InvalidMonthError>();

        f.Payslip.Hourly!.Hours.ShouldAllBe(kept => kept == 80m);
        SetHours(f, January, (2, 744m)).IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void ARealRateCountsFromItsMonthAndRemovingItGoesBackToTheOneBefore()
    {
        Fixture f = NewFixture();
        SetUp(f);

        f.Budget.TypeHourlyRate(f.Payslip.Id, 4, Rand(500m), January).IsSuccess.ShouldBeTrue();
        f.Budget.TypeHourlyRate(f.Payslip.Id, 4, Rand(420m), January).IsSuccess.ShouldBeTrue();
        List<decimal> typed = Planned(f.Pay);
        f.Budget.RemoveHourlyRate(f.Payslip.Id, 4, January).IsSuccess.ShouldBeTrue();

        typed.ShouldBe([.. Enumerable.Repeat(32_000m, 3), .. Enumerable.Repeat(33_600m, 9)]);
        Planned(f.Pay).ShouldAllBe(amount => amount == 32_000m);
        f.Budget.RemoveHourlyRate(f.Payslip.Id, 4, January).Error.ShouldBeOfType<HourlyRateNotFoundError>().Month.ShouldBe(4);
        f.Budget.RemoveHourlyRate(f.Payslip.Id, 0, January).Error.ShouldBeOfType<InvalidHourlyPayError>().Part.ShouldBe(HourlyPayPart.Month);
        f.Budget.DomainEvents.OfType<PayslipHourlyRateTypedEvent>().Count().ShouldBe(2);
        f.Budget.DomainEvents.OfType<PayslipHourlyRateRemovedEvent>().ShouldHaveSingleItem();
    }

    [Test]
    [Arguments(13, "400", HourlyPayPart.Month)]
    [Arguments(-1, "400", HourlyPayPart.Month)]
    [Arguments(1, "0", HourlyPayPart.Rate)]
    [Arguments(1, "9999999999999999", HourlyPayPart.Rate)]
    public void ARateAboveZeroForAMonthOfTheYearOrTheDecemberBeforeIsNeeded(int month, string amount, HourlyPayPart part)
    {
        Money rate = Rand(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture));
        Fixture f = NewFixture();

        f.Budget.SetUpHourlyPay(f.Payslip.Id, new HourlySetup(On(f.Pay), new HourlyRate(month, rate), 80m), January)
            .Error.ShouldBeOfType<InvalidHourlyPayError>().Part.ShouldBe(part);
        SetUp(f);
        f.Budget.TypeHourlyRate(f.Payslip.Id, month, rate, January).Error.ShouldBeOfType<InvalidHourlyPayError>().Part.ShouldBe(part);
    }

    [Test]
    public void FrozenMonthsKeepTheirHoursAndAmountsAndMonthsBeforeTheFirstRateKeepWhatTheyPlan()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(1, [new LineAmount(f.Pay.Id, Rand(10_000m))], January);

        f.Budget.SetUpHourlyPay(f.Payslip.Id, new HourlySetup(On(f.Pay), new HourlyRate(7, Rand(400m)), 80m), May).IsSuccess.ShouldBeTrue();
        SetHours(f, May, (2, 1m), (3, 9_999m), (8, 100m)).IsSuccess.ShouldBeTrue();

        f.Payslip.Hourly!.Hours.Take(3).ShouldBe([80m, 80m, 80m]);
        Planned(f.Pay).ShouldBe([.. Enumerable.Repeat(10_000m, 6), 32_000m, 40_000m, .. Enumerable.Repeat(32_000m, 4)]);
    }

    [Test]
    public void APayslipHasAPackageOrAnHourlyRateButNotBoth()
    {
        Fixture f = NewFixture();
        PackageSetup package = new(On(f.Pay), [], new TypedPackage(0, Rand(50_000m)));
        SetUp(f);

        f.Budget.SetUpPackage(f.Payslip.Id, package, January).Error.ShouldBeOfType<PayAlreadyWorkedOutError>().PayslipId.ShouldBe(f.Payslip.Id);
        f.Budget.StopPay(f.Payslip.Id, January).IsSuccess.ShouldBeTrue();
        f.Budget.TypeHourlyRate(f.Payslip.Id, 1, Rand(1m), January).Error.ShouldBeOfType<HourlyPayNotFoundError>();
        f.Budget.SetUpPackage(f.Payslip.Id, package, January).IsSuccess.ShouldBeTrue();

        f.Budget.SetUpHourlyPay(f.Payslip.Id, Setup(f), January).Error.ShouldBeOfType<PayAlreadyWorkedOutError>();
        Planned(f.Pay).ShouldAllBe(amount => amount == 50_000m);
    }

    [Test]
    public void StoppingKeepsThePayAsTypedAmounts()
    {
        Fixture f = NewFixture();
        SetUp(f);
        SetHours(f, January, (4, 100m));

        f.Budget.StopPay(f.Payslip.Id, January).IsSuccess.ShouldBeTrue();

        f.Payslip.Pay.ShouldBeNull();
        Planned(f.Pay).ShouldBe([32_000m, 32_000m, 32_000m, 40_000m, .. Enumerable.Repeat(32_000m, 8)]);
        f.Budget.Commit(6, [new LineAmount(f.Pay.Id, Rand(1m))], January).IsSuccess.ShouldBeTrue();
        f.Budget.DomainEvents.OfType<PayslipHourlyPayStoppedEvent>().ShouldHaveSingleItem();
        f.Budget.StopPay(PayslipId.NewId(), January).Error.ShouldBeOfType<PayslipNotFoundError>();
    }

    [Test]
    public void AnotherLineCanTakeThePayAndTheOldOneKeepsWhatItPlans()
    {
        Fixture f = NewFixture();
        SetUp(f);
        PayLineProblem(new ExistingPayLine(f.Tax.Id)).ShouldBe(HourlyPayPart.Line);
        PayLineProblem(new NewPayLine(" ")).ShouldBe(HourlyPayPart.Line);

        HourlyPay hourly = f.Budget.SetUpHourlyPay(f.Payslip.Id, new HourlySetup(new NewPayLine("Consulting"), null, null), May).Value;

        Line consulting = f.Budget.Lines.Single(l => l.Id == hourly.LineId);
        consulting.PayslipKind.ShouldBe(PayslipKind.Earning);
        Planned(consulting).ShouldBe([0m, 0m, 0m, 0m, .. Enumerable.Repeat(32_000m, 8)]);
        Planned(f.Pay).ShouldAllBe(amount => amount == 32_000m);
        f.Budget.PayUsing(f.Pay.Id).ShouldBeNull();
        f.Budget.SetUpHourlyPay(PayslipId.NewId(), Setup(f), January).Error.ShouldBeOfType<PayslipNotFoundError>();
        SetHours(f with { Payslip = null! }, January).Error.ShouldBeOfType<PayslipNotFoundError>();

        HourlyPayPart PayLineProblem(PayLineChoice line) =>
            f.Budget.SetUpHourlyPay(f.Payslip.Id, new HourlySetup(line, null, null), January).Error.ShouldBeOfType<InvalidHourlyPayError>().Part;
    }

    [Test]
    public void ThePayTakesNoTypedChangesKeepsItsKindAndStaysButAMonthCanBeTypedOver()
    {
        Fixture f = NewFixture();
        SetUp(f);
        Proposal proposal = f.Budget.CreateProposal("More").Value;

        f.Budget.Commit(1, [new LineAmount(f.Pay.Id, Rand(1m))], January).Error.ShouldBeOfType<LineFollowsHourlyRateError>().LineId.ShouldBe(f.Pay.Id);
        f.Budget.SetPercentage(f.Pay.Id, Percentage.Create(10m, PercentageBase.OfLine(f.Tax.Id)).Value, January).Error.ShouldBeOfType<LineFollowsHourlyRateError>();
        f.Budget.StageDatedChange(proposal.Id, f.Pay.Id, 3, Rand(1m)).Error.ShouldBeOfType<LineFollowsHourlyRateError>();
        f.Budget.FollowInflation(f.Pay.Id, true).Error.ShouldBeOfType<LineCannotFollowInflationError>();
        f.Budget.RemoveLine(f.Pay.Id, false, false, January).Error.ShouldBeOfType<LineInUseError>().Message.ShouldContain("hourly rate works out Wages");
        f.Budget.EditLine(f.Pay.Id, new LineChanges(LineType: LineType.Event), new HashSet<UserId> { Wilma }, new HashSet<BeneficiaryTagId>(), currentMonth: January)
            .Error.ShouldBeOfType<LineFollowsHourlyRateError>();

        f.Budget.Override(f.Pay.Id, 5, Rand(40_000m), January).IsSuccess.ShouldBeTrue();
        SetHours(f, January, (5, 10m)).IsSuccess.ShouldBeTrue();
        Planned(f.NetPay)[3..6].ShouldBe([24_000m, 30_000m, 24_000m]);
        f.Pay.PlannedAmounts.Single(p => p.Month == 5).CalculatedAmount.Amount.ShouldBe(4_000m);
    }

    [Test]
    public void AProposalPreviewsTheTaxAndTheNetPayThatFollowThePay()
    {
        Fixture f = NewFixture();
        SetUp(f);
        Proposal proposal = f.Budget.CreateProposal("Overtime").Value;
        f.Budget.StageOverride(proposal.Id, f.Pay.Id, 5, Rand(40_000m), January).IsSuccess.ShouldBeTrue();

        PlanPreview preview = f.Budget.Preview([proposal.Id], January).Value;

        preview.Lines.Single(l => l.Id == f.NetPay.Id).Months[4].Amount.Amount.ShouldBe(30_000m);
        preview.Lines.Single(l => l.Id == f.Pay.Id).Months[5].Layers.ShouldBe([PlanLayer.WorkedOut]);
    }

    [Test]
    public void NextYearStartsWithDecembersRateAndTheHoursOfEachMonth()
    {
        Fixture f = NewFixture();
        SetUp(f);
        SetHours(f, January, [.. Enumerable.Range(1, 12).Select(month => (month, 0m))]);
        f.Budget.TypeHourlyRate(f.Payslip.Id, 4, Rand(420m), January);
        f.Budget.LinesPlannedAtZeroAllYear(January).ShouldNotContain(f.Pay);
        SetHours(f, January, (3, 64m), (12, 7.5m));

        BudgetAggregate next = f.Budget.CopyToNextYear(dismissZeroLines: true).Value;

        HourlyPay hourly = next.Payslips.Single().Hourly.ShouldNotBeNull();
        HourlyRate carried = hourly.Rates.ShouldHaveSingleItem();
        (carried.Month, carried.Amount.Amount).ShouldBe((HourlyRate.DecemberBefore, 420m));
        hourly.Hours.ShouldBe([0m, 0m, 64m, .. Enumerable.Repeat(0m, 8), 7.5m]);
        Line pay = next.Lines.Single(l => l.Id == hourly.LineId);
        pay.CopiedFromLineId.ShouldBe(f.Pay.Id);
        Planned(pay).ShouldBe([0m, 0m, 26_880m, .. Enumerable.Repeat(0m, 8), 3_150m]);
        Planned(next.Lines.Single(l => l.CopiedFromLineId == f.NetPay.Id))[2].ShouldBe(20_160m);
    }

    private static HourlySetup Setup(Fixture f, decimal rate = 400m) => new(On(f.Pay), new HourlyRate(0, Rand(rate)), 80m);

    private static void SetUp(Fixture f, decimal rate = 400m) =>
        f.Budget.SetUpHourlyPay(f.Payslip.Id, Setup(f, rate), January).IsSuccess.ShouldBeTrue();

    private static Result<HourlyPay, BudgetError> SetHours(Fixture f, DateOnly now, params (int Month, decimal Hours)[] hours) =>
        f.Budget.SetPaidHours(f.Payslip?.Id ?? PayslipId.NewId(), hours.ToDictionary(given => given.Month, given => given.Hours), now);

    private static PayLineChoice On(Line line) => new ExistingPayLine(line.Id);

    private static List<decimal> Planned(Line line) =>
        [.. Enumerable.Range(1, 12).Select(month => line.PlannedAmounts.SingleOrDefault(p => p.Month == month)?.Amount.Amount ?? 0m)];

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static Fixture NewFixture()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Payslip payslip = budget.AddPayslip("Consulting", Wilma, new HashSet<UserId> { Wilma }).Value;
        Line Add(string name, PayslipKind kind) => budget.AddLine(
            new NewLine(
                budget.Lines.Single(l => l.Id == payslip.NetPayLineId).CategoryId,
                name,
                kind is PayslipKind.Earning ? LineDirection.Income : LineDirection.Expense,
                LineType.Fixed,
                [],
                null,
                PayslipId: payslip.Id,
                PayslipKind: kind),
            new HashSet<UserId> { Wilma },
            new HashSet<BeneficiaryTagId>()).Value;

        Fixture f = new(budget, payslip, Add("Wages", PayslipKind.Earning), Add("PAYE", PayslipKind.Tax));
        budget.SetPercentage(f.Tax.Id, Percentage.Create(25m, PercentageBase.OfPayslip(payslip.Id)).Value, January).IsSuccess.ShouldBeTrue();
        return f;
    }

    private sealed record Fixture(BudgetAggregate Budget, Payslip Payslip, Line Pay, Line Tax)
    {
        public Line NetPay => Budget.Lines.Single(l => l.Id == Payslip.NetPayLineId);
    }
}
