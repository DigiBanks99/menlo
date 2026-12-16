using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget;

/// <summary>
/// A month's table laid out from a view, with the current month pinned to May.
/// </summary>
public sealed class MonthTableViewTests
{
    private static readonly UserId Anna = UserId.NewId();
    private static readonly UserId Ben = UserId.NewId();
    private static readonly RentalUnitId Flat = RentalUnitId.NewId();
    private static readonly DateOnly January2027 = new(2027, 1, 1);
    private static readonly DateOnly May2027 = new(2027, 5, 1);
    private static readonly HashSet<UserId> Members = [Anna, Ben];
    private static readonly IReadOnlySet<RentalUnitId> Units = new HashSet<RentalUnitId> { Flat };
    private static readonly HashSet<BeneficiaryTagId> NoTags = [];

    [Test]
    public void AMembersMonthShowsTheirShareOfThePlanTheirActualTheVarianceAndTheYearToDate()
    {
        Fixture f = NewFixture();
        MemberActuals actuals = MemberActuals.From(
        [
            new MemberSplit(Anna, new ActualSplit(PaymentKind.ExpensePayment, 1, f.Rates.Id, null, 2_000m)),
            new MemberSplit(Anna, new ActualSplit(PaymentKind.ExpensePayment, 2, f.Rates.Id, null, 2_500m)),
            new MemberSplit(Ben, new ActualSplit(PaymentKind.ExpensePayment, 2, f.Rates.Id, null, 1_500m))
        ]);
        BudgetView anna = BudgetView.Personal(f.Budget, Anna, actuals);

        MonthTable table = MonthTable.ForView(2027, 2, May2027, f.Budget.Categories, anna.TableLines);

        MonthTableLine rates = table.Lines.Single();
        rates.Planned.ShouldBe(2_000m);
        rates.Actual.ShouldBe(2_500m);
        rates.IsStandIn.ShouldBeFalse();
        rates.Variance.ShouldBe(500m);
        rates.YearToDatePlanned.ShouldBe(4_000m);
        rates.YearToDateActual.ShouldBe(4_500m);
        rates.LineType.ShouldBe(LineType.Fixed);
        table.State.ShouldBe(BudgetMonthState.Frozen);
        table.Net.Planned.ShouldBe(-2_000m);
        table.Net.Actual.ShouldBe(-2_500m);
    }

    [Test]
    public void AMonthWithNoPaymentStandsInTheMembersPlannedShare()
    {
        Fixture f = NewFixture();
        MemberActuals actuals = MemberActuals.From(
        [
            new MemberSplit(Ben, new ActualSplit(PaymentKind.ExpensePayment, 1, f.Rates.Id, null, 4_000m))
        ]);
        BudgetView anna = BudgetView.Personal(f.Budget, Anna, actuals);

        // Ben paid it all in January: Anna paid nothing, which is her actual, not a stand-in
        MonthTableLine paidByBen = MonthTable.ForView(2027, 1, May2027, f.Budget.Categories, anna.TableLines).Lines.Single();
        paidByBen.Actual.ShouldBe(0m);
        paidByBen.IsStandIn.ShouldBeFalse();

        // Nothing was paid in February: the plan stands in, split by who pays
        MonthTableLine standIn = MonthTable.ForView(2027, 2, May2027, f.Budget.Categories, anna.TableLines).Lines.Single();
        standIn.Actual.ShouldBe(2_000m);
        standIn.IsStandIn.ShouldBeTrue();
        standIn.YearToDateActual.ShouldBe(2_000m);
    }

    [Test]
    public void ARentalUnitsMonthListsItsIncomeAndCostSharesAndItsNetIsTheProfit()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        Line water = budget.AddLine(
            new NewLine(home.Id, "Water", LineDirection.Expense, LineType.Fixed, [new Payer(Anna, 100)], Beneficiary.Household),
            Members,
            NoTags,
            Units).Value;
        Line recovery = budget.AddLine(
            new NewLine(home.Id, "Utility recovery", LineDirection.Income, LineType.Fixed, [new Payer(Anna, 100)], Beneficiary.Household, RentalUnitId: Flat),
            Members,
            NoTags,
            Units).Value;
        Line other = budget.AddLine(
            new NewLine(home.Id, "Garden", LineDirection.Expense, LineType.Fixed, [new Payer(Anna, 100)], Beneficiary.Household),
            Members,
            NoTags,
            Units).Value;
        budget.Commit(1, [Amount(water, 3_000), Amount(recovery, 1_500), Amount(other, 700)], January2027);
        budget.SetRentalShare(water.Id, Flat, 1, 30m, January2027, Units);
        RentalView view = RentalView.Of(2027, Flat, budget.Lines, Actuals.None, May2027, budget.TriggerMonths);

        MonthTable table = MonthTable.ForView(2027, 7, May2027, budget.Categories, [.. view.Lines.Select(line => line.ToViewLine())]);

        table.Lines.Select(l => l.Name).ShouldBe(["Utility recovery", "Water"], ignoreOrder: true);
        table.Lines.Single(l => l.Name == "Water").Planned.ShouldBe(900m);
        table.Lines.Single(l => l.Name == "Utility recovery").Planned.ShouldBe(1_500m);
        table.Net.Planned.ShouldBe(view.Months[6].ProfitPlanned);
        table.Net.Planned.ShouldBe(600m);
    }

    [Test]
    public void AWhoPaysChangeSplitsTheLineByTheProposedSharesFromItsMonthWithTheStoredSharesAsStoredFigures()
    {
        Fixture f = NewFixture();
        Proposal proposal = f.Budget.CreateProposal("Ben pays rates").Value;
        f.Budget.StagePayersChange(proposal.Id, f.Rates.Id, 7, [new Payer(Ben, 100)], Members).IsSuccess.ShouldBeTrue();
        PlanPreview preview = f.Budget.Preview([proposal.Id], May2027).Value;
        BudgetView anna = BudgetView.Personal(f.Budget, Anna, MemberActuals.None, preview);
        BudgetView ben = BudgetView.Personal(f.Budget, Ben, MemberActuals.None, preview);

        MonthTable annaJune = MonthTable.ForView(2027, 6, May2027, f.Budget.Categories, anna.TableLines);
        MonthTable annaJuly = MonthTable.ForView(2027, 7, May2027, f.Budget.Categories, anna.TableLines);
        MonthTable benJuly = MonthTable.ForView(2027, 7, May2027, f.Budget.Categories, ben.TableLines);

        annaJune.Lines.Single().Planned.ShouldBe(2_000m);
        annaJune.Lines.Single().StoredPlanned.ShouldBeNull();
        annaJuly.Lines.Single().Planned.ShouldBe(0m);
        annaJuly.Lines.Single().StoredPlanned.ShouldBe(2_000m);
        annaJuly.Lines.Single().StoredYearToDatePlanned.ShouldBe(14_000m);
        annaJuly.Net.Planned.ShouldBe(0m);
        annaJuly.Net.StoredPlanned.ShouldBe(-2_000m);
        benJuly.Lines.Single().Planned.ShouldBe(4_000m);
        benJuly.Lines.Single().StoredPlanned.ShouldBe(2_000m);
        benJuly.Net.Planned.ShouldBe(-4_000m);

        BudgetView household = BudgetView.Household([anna, ben]);
        MonthTable householdJuly = MonthTable.ForView(2027, 7, May2027, f.Budget.Categories, household.TableLines);
        householdJuly.Lines.Single().Planned.ShouldBe(4_000m);
        householdJuly.Lines.Single().StoredPlanned.ShouldBeNull();
        householdJuly.Net.Planned.ShouldBe(annaJuly.Net.Planned + benJuly.Net.Planned);
    }

    [Test]
    public void FrozenMonthsAreTheSameWithAndWithoutThePreview()
    {
        Fixture f = NewFixture();
        Proposal proposal = f.Budget.CreateProposal("Raise rates").Value;
        f.Budget.StageDatedChange(proposal.Id, f.Rates.Id, 2, Rand(5_000));
        PlanPreview preview = f.Budget.Preview([proposal.Id], May2027).Value;

        MonthTable plain = MonthTable.ForView(2027, 3, May2027, f.Budget.Categories, BudgetView.Personal(f.Budget, Anna, MemberActuals.None).TableLines);
        MonthTable previewed = MonthTable.ForView(2027, 3, May2027, f.Budget.Categories, BudgetView.Personal(f.Budget, Anna, MemberActuals.None, preview).TableLines);

        previewed.Lines.Single().Planned.ShouldBe(plain.Lines.Single().Planned);
        previewed.Lines.Single().StoredPlanned.ShouldBeNull();
        previewed.Net.StoredPlanned.ShouldBeNull();
        previewed.Net.Planned.ShouldBe(plain.Net.Planned);
    }

    [Test]
    public void WithoutAPreviewNothingHasAStoredFigure()
    {
        Fixture f = NewFixture();

        MonthTable table = MonthTable.ForView(2027, 7, May2027, f.Budget.Categories, BudgetView.Personal(f.Budget, Anna, MemberActuals.None).TableLines);

        table.Lines.ShouldAllBe(l => l.StoredPlanned == null && l.StoredYearToDatePlanned == null && l.ProposalId == null);
        table.Categories.ShouldAllBe(c => c.StoredPlanned == null);
        table.Net.StoredPlanned.ShouldBeNull();
    }

    private static Fixture NewFixture()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        Line rates = budget.AddLine(
            new NewLine(home.Id, "Rates", LineDirection.Expense, LineType.Fixed, [new Payer(Anna, 50), new Payer(Ben, 50)], Beneficiary.Household),
            Members,
            NoTags).Value;
        budget.Commit(1, [Amount(rates, 4_000)], January2027);

        return new Fixture(budget, rates);
    }

    private static LineAmount Amount(Line line, decimal amount) => new(line.Id, Rand(amount));

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private sealed record Fixture(BudgetAggregate Budget, Line Rates);
}
