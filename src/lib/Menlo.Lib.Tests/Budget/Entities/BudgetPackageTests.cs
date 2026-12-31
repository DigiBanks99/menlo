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
/// A payslip whose pay is worked out from its package. It has an allowance of R1 000 and a medical aid of R4 000 after tax,
/// and in December a tax of R15 000 on R48 500 with a top rate of 40%. The provident fund takes 5% and isn't taxed, the
/// disability cover 0.3%, and the funeral cover R10.
/// </summary>
public sealed class BudgetPackageTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly DateOnly January = new(2027, 1, 1);
    private static readonly DateOnly May = new(2027, 5, 1);

    [Test]
    [Arguments("50000.00", "2500.00", "150.00", "47340.00", "48500.00", "15000.00", "29340.00")]
    [Arguments("52500.00", "2625.00", "157.50", "49707.50", "50875.00", "15950.00", "30757.50")]
    [Arguments("52490.00", "2624.50", "157.47", "49698.03", "50865.50", "15946.20", "30751.83")]
    public void EveryAmountOfThePayslipFollowsThePackageToTheCent(
        string package, string provident, string disability, string cash, string taxable, string tax, string netPay)
    {
        Fixture f = NewFixture();

        SetUp(f, Amount(package));

        Planned(f.Provident).ShouldAllBe(amount => amount == Amount(provident));
        Planned(f.Disability).ShouldAllBe(amount => amount == Amount(disability));
        Planned(f.Funeral).ShouldAllBe(amount => amount == 10m);
        Planned(f.Cash).ShouldAllBe(amount => amount == Amount(cash));
        f.Budget.TaxableIncome(f.Payslip.Id).Value.ShouldAllBe(amount => amount.Amount == Amount(taxable));
        Planned(f.Tax).ShouldAllBe(amount => amount == Amount(tax));
        Planned(f.NetPay).ShouldAllBe(amount => amount == Amount(netPay));
    }

    [Test]
    public void ARealPackageCountsFromItsMonthAndEarlierMonthsStay()
    {
        Fixture f = NewFixture();
        SetUp(f, 50_000m);

        f.Budget.TypePackage(f.Payslip.Id, 4, Rand(52_490m), January).IsSuccess.ShouldBeTrue();

        Planned(f.Cash).ShouldBe([.. Enumerable.Repeat(47_340m, 3), .. Enumerable.Repeat(49_698.03m, 9)]);
        Planned(f.NetPay).ShouldBe([.. Enumerable.Repeat(29_340m, 3), .. Enumerable.Repeat(30_751.83m, 9)]);
        f.Budget.DomainEvents.OfType<PayslipPackageTypedEvent>().ShouldHaveSingleItem().Month.ShouldBe(4);
    }

    [Test]
    public void ALaterPackageForTheSameMonthReplacesItAndRemovingItGoesBackToTheOneBefore()
    {
        Fixture f = NewFixture();
        SetUp(f, 50_000m);
        f.Budget.TypePackage(f.Payslip.Id, 4, Rand(60_000m), January);

        f.Budget.TypePackage(f.Payslip.Id, 4, Rand(52_490m), January);
        List<decimal> replaced = Planned(f.Cash);
        f.Budget.RemoveTypedPackage(f.Payslip.Id, 4, January).IsSuccess.ShouldBeTrue();

        replaced[11].ShouldBe(49_698.03m);
        Planned(f.Cash).ShouldAllBe(amount => amount == 47_340m);
        f.Budget.RemoveTypedPackage(f.Payslip.Id, 4, January).Error.ShouldBeOfType<TypedPackageNotFoundError>();
        f.Budget.RemoveTypedPackage(f.Payslip.Id, 0, January).Error.ShouldBeOfType<InvalidPackageError>().Part.ShouldBe(PackagePart.Month);
    }

    [Test]
    public void MonthsBeforeTheFirstPackageAndFrozenMonthsKeepWhatTheyPlan()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(1, [new LineAmount(f.Cash.Id, Rand(40_000m)), new LineAmount(f.Provident.Id, Rand(2_000m))], January);

        SetUp(f, 50_000m, month: 7, now: May);

        Planned(f.Cash).ShouldBe([.. Enumerable.Repeat(40_000m, 6), .. Enumerable.Repeat(47_340m, 6)]);
        Planned(f.Provident).ShouldBe([.. Enumerable.Repeat(2_000m, 6), .. Enumerable.Repeat(2_500m, 6)]);
        LayersIn(f, f.Cash, 6).ShouldBe([PlanLayer.Baseline]);
        LayersIn(f, f.Cash, 7).ShouldBe([PlanLayer.WorkedOut]);
    }

    [Test]
    public void AFundTypedOverInAMonthCountsWithThatAmount()
    {
        Fixture f = NewFixture();
        SetUp(f, 50_000m);

        f.Budget.Override(f.Provident.Id, 3, Rand(5_000m), January).IsSuccess.ShouldBeTrue();

        Planned(f.Cash)[1..4].ShouldBe([47_340m, 44_840m, 47_340m]);
        f.Budget.RemoveOverride(f.Provident.Id, 3, January).IsSuccess.ShouldBeTrue();
        Planned(f.Cash)[2].ShouldBe(47_340m);
    }

    [Test]
    public void FundsThatAreMoreThanThePackageAreRefusedAndNothingChanges()
    {
        Fixture f = NewFixture();
        f.Budget.SetUpPackage(f.Payslip.Id, Setup(f, 50_000m) with { Funds = [new(On(f.Funeral), new FixedFundAmount(Rand(50_000.01m)))] }, January)
            .Error.ShouldBeOfType<InvalidPackageError>().Part.ShouldBe(PackagePart.Funds);
        f.Payslip.Package.ShouldBeNull();
        SetUp(f, 50_000m);
        f.Budget.Override(f.Provident.Id, 3, Rand(1_000m), January);

        f.Budget.TypePackage(f.Payslip.Id, 6, Rand(5m), January).Error.ShouldBeOfType<InvalidPackageError>().Part.ShouldBe(PackagePart.Funds);
        f.Budget.Override(f.Provident.Id, 4, Rand(49_900m), January).Error.ShouldBeOfType<InvalidPackageError>();
        f.Budget.Override(f.Provident.Id, 4, Rand(49_840m), January).IsSuccess.ShouldBeTrue();

        Planned(f.Cash)[2..5].ShouldBe([48_840m, 0m, 47_340m]);
    }

    [Test]
    public void AMonthThatOnlyFitsBecauseAFundIsTypedOverKeepsThatAmount()
    {
        Fixture f = NewFixture();
        f.Budget.Override(f.Funeral.Id, 1, Rand(0m), January);
        PackageSetup setup = Setup(f, 100m) with { Funds = [new(On(f.Funeral), new FixedFundAmount(Rand(200m)))] };

        f.Budget.SetUpPackage(f.Payslip.Id, setup, January).IsFailure.ShouldBeTrue();
        Enumerable.Range(2, 11).ToList().ForEach(month => f.Budget.Override(f.Funeral.Id, month, Rand(0m), January));
        f.Budget.SetUpPackage(f.Payslip.Id, setup, January).IsFailure.ShouldBeTrue("next year starts without the typed over months");
        f.Budget.SetUpPackage(f.Payslip.Id, setup with { FirstPackage = new TypedPackage(0, Rand(200m)) }, January).IsSuccess.ShouldBeTrue();
        f.Budget.TypePackage(f.Payslip.Id, 1, Rand(100m), January).IsFailure.ShouldBeTrue();
        f.Budget.TypePackage(f.Payslip.Id, 12, Rand(300m), January).IsSuccess.ShouldBeTrue();
        f.Budget.TypePackage(f.Payslip.Id, 1, Rand(100m), January).IsSuccess.ShouldBeTrue();

        f.Budget.RemoveOverride(f.Funeral.Id, 2, January).Error.ShouldBeOfType<InvalidPackageError>();

        Planned(f.Cash).ShouldBe([.. Enumerable.Repeat(100m, 11), 300m]);
    }

    [Test]
    [Arguments(0, 0)]
    [Arguments(13, 50_000)]
    [Arguments(-1, 50_000)]
    [Arguments(1, 0)]
    public void APackageAboveZeroForAMonthOfTheYearOrTheDecemberBeforeIsNeeded(int month, int amount)
    {
        Fixture f = NewFixture();

        f.Budget.SetUpPackage(f.Payslip.Id, Setup(f, amount, month), January).Error.ShouldBeOfType<InvalidPackageError>()
            .Part.ShouldBe(amount == 0 ? PackagePart.Amount : PackagePart.Month);

        SetUp(f, 50_000m);
        f.Budget.TypePackage(f.Payslip.Id, month, Rand(amount), January).Error.ShouldBeOfType<InvalidPackageError>();
    }

    [Test]
    public void AFundsPercentageIsFromZeroToAHundredWithFourDecimals()
    {
        Fixture f = NewFixture();

        BudgetError? With(FundShare share) =>
            f.Budget.SetUpPackage(f.Payslip.Id, Setup(f, 50_000m) with { Funds = [new(On(f.Provident), share)] }, January) is { IsFailure: true } refused
                ? refused.Error
                : null;

        With(new PercentOfPackage(100.0001m)).ShouldBeOfType<InvalidPackageError>();
        With(new PercentOfPackage(-1m)).ShouldBeOfType<InvalidPackageError>();
        With(new PercentOfPackage(1.23456m)).ShouldBeOfType<InvalidPackageError>();
        With(new FixedFundAmount(Rand(-1m))).ShouldBeOfType<InvalidPackageError>();
        With(new PercentOfPackage(100m)).ShouldBeNull();
        Planned(f.Cash).ShouldAllBe(amount => amount == 0m);
    }

    [Test]
    public void OnlyTheRightLinesOfThePayslipCanBeUsedAndEachOnce()
    {
        Fixture f = NewFixture();
        PackageSetup setup = Setup(f, 50_000m);
        FundShare share = new PercentOfPackage(1m);

        PackagePart? With(PackageSetup changed) => f.Budget.SetUpPackage(f.Payslip.Id, changed, January) is { IsFailure: true } refused
            ? refused.Error.ShouldBeOfType<InvalidPackageError>().Part
            : null;

        With(setup with { Cash = On(f.Provident) }).ShouldBe(PackagePart.Cash);
        With(setup with { Cash = On(f.NetPay) }).ShouldBe(PackagePart.Cash);
        With(setup with { Cash = new NewPackageLine(" ") }).ShouldBe(PackagePart.Cash);
        With(setup with { Funds = [new(On(f.Allowance), share)] }).ShouldBe(PackagePart.Funds);
        With(setup with { Funds = [new(On(f.Provident), share), new(On(f.Provident), share)] }).ShouldBe(PackagePart.Funds);
        Edit(f, f.Provident, new LineChanges(LineType: LineType.Event)).IsSuccess.ShouldBeTrue();
        With(setup).ShouldBe(PackagePart.Funds);
        f.Budget.SetUpPackage(PayslipId.NewId(), setup, January).Error.ShouldBeOfType<PayslipNotFoundError>();
        f.Budget.TypePackage(f.Payslip.Id, 1, Rand(1m), January).Error.ShouldBeOfType<PackageNotFoundError>();
        f.Budget.StopPackage(f.Payslip.Id, January).Error.ShouldBeOfType<PackageNotFoundError>();
    }

    [Test]
    public void NewLinesGoWithThePayslipsOtherLinesAndAreTheMembersOwn()
    {
        Fixture f = NewFixture();
        CategoryId elsewhere = f.Budget.AddCategory("Pay", parentId: null).Value.Id;
        foreach (Line line in new[] { f.Cash, f.Allowance, f.Medical, f.Tax, f.Provident, f.Disability })
        {
            Edit(f, line, new LineChanges(CategoryId: elsewhere)).IsSuccess.ShouldBeTrue();
        }

        PackagePay package = f.Budget.SetUpPackage(
            f.Payslip.Id,
            new PackageSetup(
                new NewPackageLine("Basic"),
                [new(new NewPackageLine("Pension", IsTaxed: false), new PercentOfPackage(10m))],
                new TypedPackage(0, Rand(50_000m))),
            January).Value;

        Line cash = f.Budget.Lines.Single(l => l.Id == package.CashLineId);
        Line pension = f.Budget.Lines.Single(l => l.Id == package.Funds.Single().LineId);
        cash.PayslipKind.ShouldBe(PayslipKind.Earning);
        cash.Direction.ShouldBe(LineDirection.Income);
        Planned(cash).ShouldAllBe(amount => amount == 45_000m);
        pension.PayslipKind.ShouldBe(PayslipKind.CompanyContribution);
        pension.IsTaxed.ShouldBeFalse();
        Planned(pension).ShouldAllBe(amount => amount == 5_000m);
        foreach (Line line in new[] { cash, pension })
        {
            line.CategoryId.ShouldBe(elsewhere);
            line.LineType.ShouldBe(LineType.Fixed);
            line.Payers.ShouldHaveSingleItem().UserId.ShouldBe(Wilma);
            line.BeneficiaryMemberId.ShouldBe(Wilma);
        }
    }

    [Test]
    public void ALineTakenInLosesItsPercentageTypedChangesAndInflationAndKeepsAMonthTypedOver()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(1, [new LineAmount(f.Cash.Id, Rand(40_000m))], January);
        f.Budget.Commit(8, [new LineAmount(f.Cash.Id, Rand(41_000m))], January);
        f.Budget.FollowInflation(f.Cash.Id, true).IsSuccess.ShouldBeTrue();
        f.Budget.SetPercentage(f.Provident.Id, Percentage.Create(5m, PercentageBase.OfLine(f.Cash.Id)).Value, January).IsSuccess.ShouldBeTrue();
        f.Budget.Override(f.Cash.Id, 9, Rand(1m), January);

        SetUp(f, 50_000m, now: May);

        f.Cash.FollowsInflation.ShouldBeFalse();
        f.Budget.CanFollowInflation(f.Cash).ShouldBeFalse();
        f.Provident.Percentage.ShouldBeNull();
        f.Cash.Changes.ShouldHaveSingleItem().Month.ShouldBe(1);
        Planned(f.Cash).ShouldBe([.. Enumerable.Repeat(40_000m, 4), .. Enumerable.Repeat(47_340m, 4), 1m, .. Enumerable.Repeat(47_340m, 3)]);
    }

    [Test]
    public void ALineThatFollowsTheCashIsPlannedAfterIt()
    {
        Fixture f = NewFixture();
        SetUp(f, 50_000m);
        f.Budget.SetPercentage(f.Medical.Id, Percentage.Create(10m, PercentageBase.OfLine(f.Cash.Id)).Value, January).IsSuccess.ShouldBeTrue();

        f.Budget.TypePackage(f.Payslip.Id, 2, Rand(52_500m), January);

        Planned(f.Medical)[..2].ShouldBe([4_734m, 4_970.75m]);
        Planned(f.NetPay)[1].ShouldBe(49_707.50m + 1_000m - 15_950m - 4_970.75m);
    }

    [Test]
    public void TheCashAndTheFundsCannotFollowALineThatFollowsThem()
    {
        Fixture f = NewFixture();
        SetUp(f, 50_000m);
        f.Budget.SetPercentage(f.Allowance.Id, Percentage.Create(10m, PercentageBase.OfLine(f.Cash.Id)).Value, January).IsSuccess.ShouldBeTrue();

        foreach (Line line in new[] { f.Cash, f.Provident })
        {
            f.Budget.SetPercentage(line.Id, Percentage.Create(10m, PercentageBase.OfLine(f.Allowance.Id)).Value, January)
                .Error.ShouldBeOfType<LineFollowsPackageError>().LineId.ShouldBe(line.Id);
            f.Budget.CanFollow(line.Id, PercentageBase.OfLine(f.Allowance.Id)).ShouldBeFalse();
        }
    }

    [Test]
    public void TheLinesOfThePackageTakeNoTypedChangesKeepTheirKindAndStay()
    {
        Fixture f = NewFixture();
        SetUp(f, 50_000m);

        foreach (Line line in new[] { f.Cash, f.Funeral })
        {
            f.Budget.Commit(1, [new LineAmount(line.Id, Rand(1m))], January).Error.ShouldBeOfType<LineFollowsPackageError>();
            f.Budget.AddYearlyChange(line.Id, 3, 5m, null, January).Error.ShouldBeOfType<LineFollowsPackageError>();
            f.Budget.FollowInflation(line.Id, true).Error.ShouldBeOfType<LineCannotFollowInflationError>();
            Edit(f, line, new LineChanges(LineType: LineType.Event)).Error.ShouldBeOfType<LineFollowsPackageError>();
            Edit(f, line, new LineChanges(PayslipId: f.Payslip.Id, PayslipKind: PayslipKind.DeductionAfterTax)).Error.ShouldBeOfType<LineFollowsPackageError>();
            f.Budget.RemoveLine(line.Id, false, false, January).Error.ShouldBeOfType<LineInUseError>();
        }

        Edit(f, f.Provident, new LineChanges(IsTaxed: true)).IsSuccess.ShouldBeTrue();
        Planned(f.Tax).ShouldAllBe(tax => tax == 16_000m);
    }

    [Test]
    public void AFundThatIsTakenOutKeepsWhatItPlansAndCanBeRemoved()
    {
        Fixture f = NewFixture();
        SetUp(f, 50_000m);

        f.Budget.SetUpPackage(
            f.Payslip.Id,
            new PackageSetup(On(f.Cash), [new(On(f.Funeral), new PercentOfPackage(1m)), new(On(f.Provident), new PercentOfPackage(6m))], null),
            May).IsSuccess.ShouldBeTrue();

        f.Payslip.Package!.Funds.Select(fund => fund.LineId).ShouldBe([f.Funeral.Id, f.Provident.Id]);
        Planned(f.Cash).ShouldBe([.. Enumerable.Repeat(47_340m, 4), .. Enumerable.Repeat(46_500m, 8)]);
        Planned(f.Disability).ShouldAllBe(amount => amount == 150m);
        f.Budget.Commit(6, [new LineAmount(f.Disability.Id, Rand(1m))], May).IsSuccess.ShouldBeTrue();
        f.Budget.RemoveLine(f.Disability.Id, false, false, May).IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void StoppingKeepsWhatTheLinesPlanAsTypedAmountsAndTheKnownTax()
    {
        Fixture f = NewFixture();
        SetUp(f, 50_000m);
        f.Budget.TypePackage(f.Payslip.Id, 4, Rand(52_490m), January);
        List<decimal> cash = Planned(f.Cash);
        List<decimal> netPay = Planned(f.NetPay);

        f.Budget.StopPackage(f.Payslip.Id, January).IsSuccess.ShouldBeTrue();

        f.Payslip.Package.ShouldBeNull();
        f.Payslip.KnownTaxLineId.ShouldBe(f.Tax.Id);
        Planned(f.Cash).ShouldBe(cash);
        Planned(f.NetPay).ShouldBe(netPay);
        f.Cash.Changes.Select(change => change.Month).ShouldBe([1, 4]);
        f.Budget.Commit(6, [new LineAmount(f.Cash.Id, Rand(1m))], January).IsSuccess.ShouldBeTrue();
        f.Budget.DomainEvents.OfType<PayslipPackageStoppedEvent>().ShouldHaveSingleItem();
    }

    [Test]
    public void NextYearStartsWithDecembersPackageAndTheSameFundsAndAlwaysHasTheLines()
    {
        Fixture f = NewFixture();
        SetUp(f, 50_000m);
        f.Budget.SetUpPackage(
            f.Payslip.Id,
            Setup(f, 50_000m) with { Funds = [.. Setup(f, 50_000m).Funds.Take(2), new(On(f.Funeral), new FixedFundAmount(Rand(0m)))] },
            January).IsSuccess.ShouldBeTrue();
        f.Budget.TypePackage(f.Payslip.Id, 4, Rand(52_500m), January);

        f.Budget.LinesPlannedAtZeroAllYear(January).ShouldNotContain(f.Funeral);
        BudgetAggregate next = f.Budget.CopyToNextYear(dismissZeroLines: true).Value;

        PackagePay package = next.Payslips.Single().Package.ShouldNotBeNull();
        TypedPackage carried = package.TypedPackages.ShouldHaveSingleItem();
        carried.Month.ShouldBe(TypedPackage.DecemberBefore);
        carried.Amount.Amount.ShouldBe(52_500m);
        package.Funds.Select(fund => CopyOf(next, fund.LineId)).ShouldBe([f.Provident.Id, f.Disability.Id, f.Funeral.Id]);
        CopyOf(next, package.CashLineId).ShouldBe(f.Cash.Id);
        Planned(next.Lines.Single(l => l.Id == package.CashLineId)).ShouldAllBe(amount => amount == 49_717.50m);
        Planned(next.Lines.Single(l => l.CopiedFromLineId == f.Tax.Id)).ShouldAllBe(amount => amount == 15_950m);
    }

    [Test]
    public void AProposalCannotTypeOnTheLinesAndPreviewsTheTaxAndNetPayThatFollowAnotherLine()
    {
        Fixture f = NewFixture();
        SetUp(f, 50_000m);
        Proposal proposal = f.Budget.CreateProposal("More").Value;

        f.Budget.StageDatedChange(proposal.Id, f.Cash.Id, 3, Rand(1m)).Error.ShouldBeOfType<LineFollowsPackageError>();
        f.Budget.StageDatedChange(proposal.Id, f.Allowance.Id, 3, Rand(2_000m)).IsSuccess.ShouldBeTrue();
        f.Budget.StageOverride(proposal.Id, f.Provident.Id, 5, Rand(3_500m), January).IsSuccess.ShouldBeTrue();

        PlanPreview preview = f.Budget.Preview([proposal.Id], January).Value;

        AmountIn(preview, f.Tax, 3).ShouldBe(15_400m);
        AmountIn(preview, f.NetPay, 3).ShouldBe(29_340m + 1_000m - 400m);
        AmountIn(preview, f.Cash, 5).ShouldBe(46_340m);
        preview.Lines.Single(l => l.Id == f.Cash.Id).Months[4].Layers.ShouldBe([PlanLayer.WorkedOut]);
    }

    [Test]
    public void AProposalWithFundsThatAreMoreThanThePackageCannotBeCommitted()
    {
        Fixture f = NewFixture();
        SetUp(f, 50_000m);
        Proposal proposal = f.Budget.CreateProposal("Too much").Value;
        f.Budget.StageOverride(proposal.Id, f.Provident.Id, 5, Rand(50_000m), January).IsSuccess.ShouldBeTrue();

        AmountIn(f.Budget.Preview([proposal.Id], January).Value, f.Cash, 5).ShouldBe(0m);
        f.Budget.CommitProposal(proposal.Id, January).Error.ShouldBeOfType<InvalidPackageError>();
    }

    [Test]
    public void AChangeStagedBeforeThePackageTookTheLineOverIsRefusedAtCommit()
    {
        Fixture f = NewFixture();
        Proposal proposal = f.Budget.CreateProposal("Before").Value;
        f.Budget.StageDatedChange(proposal.Id, f.Cash.Id, 3, Rand(1m)).IsSuccess.ShouldBeTrue();
        SetUp(f, 50_000m);

        f.Budget.CommitProposal(proposal.Id, January).Error.ShouldBeOfType<LineFollowsPackageError>();
    }

    private static decimal AmountIn(PlanPreview preview, Line line, int month) =>
        preview.Lines.Single(l => l.Id == line.Id).Months[month - 1].Amount.Amount;

    private static LineId? CopyOf(BudgetAggregate next, LineId lineId) => next.Lines.Single(l => l.Id == lineId).CopiedFromLineId;

    private static IReadOnlyList<PlanLayer> LayersIn(Fixture f, Line line, int month) => f.Budget
        .Preview([Touching(f, line)], May).Value.Lines.Single(l => l.Id == line.Id).Months[month - 1].Layers;

    private static ProposalId Touching(Fixture f, Line line)
    {
        Proposal proposal = f.Budget.CreateProposal($"Look {Guid.NewGuid()}").Value;
        f.Budget.StageOverride(proposal.Id, line.Id, 12, Rand(1m), May).IsSuccess.ShouldBeTrue();
        return proposal.Id;
    }

    private static void SetUp(Fixture f, decimal package, int month = 0, DateOnly? now = null) =>
        f.Budget.SetUpPackage(f.Payslip.Id, Setup(f, package, month), now ?? January).IsSuccess.ShouldBeTrue();

    private static PackageSetup Setup(Fixture f, decimal package, int month = 0) => new(
        On(f.Cash),
        [
            new(On(f.Provident), new PercentOfPackage(5m)),
            new(On(f.Disability), new PercentOfPackage(0.3m)),
            new(On(f.Funeral), new FixedFundAmount(Rand(10m)))
        ],
        new TypedPackage(month, Rand(package)));

    private static PackageLineChoice On(Line line) => new ExistingPackageLine(line.Id);

    private static Result<Line, BudgetError> Edit(Fixture f, Line line, LineChanges changes) =>
        f.Budget.EditLine(line.Id, changes, new HashSet<UserId> { Wilma }, new HashSet<BeneficiaryTagId>(), currentMonth: January);

    private static List<decimal> Planned(Line line) =>
        [.. Enumerable.Range(1, 12).Select(month => line.PlannedAmounts.SingleOrDefault(p => p.Month == month)?.Amount.Amount ?? 0m)];

    private static decimal Amount(string amount) => decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture);

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static Fixture NewFixture()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Payslip payslip = budget.AddPayslip("Main job", Wilma, new HashSet<UserId> { Wilma }).Value;
        Line Add(string name, PayslipKind kind, bool isTaxed = true) => budget.AddLine(
            new NewLine(
                budget.Lines.Single(l => l.Id == payslip.NetPayLineId).CategoryId,
                name,
                kind is PayslipKind.Earning ? LineDirection.Income : LineDirection.Expense,
                LineType.Fixed,
                [],
                null,
                PayslipId: payslip.Id,
                PayslipKind: kind,
                IsTaxed: isTaxed),
            new HashSet<UserId> { Wilma },
            new HashSet<BeneficiaryTagId>()).Value;

        Fixture f = new(
            budget,
            payslip,
            Add("Cash", PayslipKind.Earning),
            Add("Allowance", PayslipKind.Earning),
            Add("Provident fund", PayslipKind.CompanyContribution, isTaxed: false),
            Add("Disability", PayslipKind.CompanyContribution),
            Add("Funeral", PayslipKind.CompanyContribution),
            Add("PAYE", PayslipKind.Tax),
            Add("Medical aid", PayslipKind.DeductionAfterTax));
        budget.Commit(1, [new LineAmount(f.Allowance.Id, Rand(1_000m)), new LineAmount(f.Medical.Id, Rand(4_000m))], January).IsSuccess.ShouldBeTrue();
        budget.SetKnownTax(payslip.Id, 0, Rand(15_000m), Rand(48_500m), 40m, null, January).IsSuccess.ShouldBeTrue();
        return f;
    }

    private sealed record Fixture(
        BudgetAggregate Budget, Payslip Payslip, Line Cash, Line Allowance, Line Provident, Line Disability, Line Funeral, Line Tax, Line Medical)
    {
        public Line NetPay => Budget.Lines.Single(l => l.Id == Payslip.NetPayLineId);
    }
}
