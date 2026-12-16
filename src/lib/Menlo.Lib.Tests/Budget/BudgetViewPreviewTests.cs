using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget;

/// <summary>
/// The personal, household and rental unit views with proposals previewed, with the current month pinned to May.
/// </summary>
public sealed class BudgetViewPreviewTests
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
    public void ASharedLineRaisedFromJuneShowsEachMembersPreviewedShareWithTheStoredOneAndTheNetFollows()
    {
        Fixture f = NewFixture();
        Proposal proposal = f.Budget.CreateProposal("Raise rates").Value;
        f.Budget.StageDatedChange(proposal.Id, f.Rates.Id, 6, Rand(5_000)).IsSuccess.ShouldBeTrue();
        PlanPreview preview = f.Budget.Preview([proposal.Id], May2027).Value;

        BudgetView anna = BudgetView.Personal(f.Budget, Anna, MemberActuals.None, preview);

        ViewLine rates = anna.Lines.Single();
        rates.Planned[4].ShouldBe(2_000m);
        rates.Planned[5].ShouldBe(2_500m);
        rates.StoredPlanned.ShouldNotBeNull().ShouldBe([.. Enumerable.Repeat(2_000m, 12)]);
        rates.Actual[5].ShouldBe(2_500m);
        anna.Totals.NetPlanned[4].ShouldBe(-2_000m);
        anna.Totals.NetPlanned[5].ShouldBe(-2_500m);
        anna.Totals.StoredNetPlanned.ShouldNotBeNull().ShouldBe([.. Enumerable.Repeat(-2_000m, 12)]);
        anna.Totals.StoredExpensesPlanned.ShouldNotBeNull()[5].ShouldBe(2_000m);
    }

    [Test]
    public void APreviewedWhoPaysChangeMovesTheShareBetweenMembersFromItsMonthAndTheHouseholdIsUnchanged()
    {
        Fixture f = NewFixture();
        Proposal proposal = f.Budget.CreateProposal("Ben pays rates").Value;
        f.Budget.StagePayersChange(proposal.Id, f.Rates.Id, 7, [new Payer(Ben, 100)], Members).IsSuccess.ShouldBeTrue();
        PlanPreview preview = f.Budget.Preview([proposal.Id], May2027).Value;

        BudgetView anna = BudgetView.Personal(f.Budget, Anna, MemberActuals.None, preview);
        BudgetView ben = BudgetView.Personal(f.Budget, Ben, MemberActuals.None, preview);
        BudgetView household = BudgetView.Household([anna, ben]);

        anna.Lines.Single().Planned[5].ShouldBe(2_000m);
        anna.Lines.Single().Planned[6].ShouldBe(0m);
        anna.Lines.Single().StoredPlanned.ShouldNotBeNull()[6].ShouldBe(2_000m);
        ben.Lines.Single().Planned[6].ShouldBe(4_000m);
        ben.Lines.Single().StoredPlanned.ShouldNotBeNull()[6].ShouldBe(2_000m);
        anna.Totals.NetPlanned[6].ShouldBe(0m);
        anna.Totals.StoredNetPlanned.ShouldNotBeNull()[6].ShouldBe(-2_000m);
        ben.Totals.NetPlanned[6].ShouldBe(-4_000m);

        household.Lines.Single().Planned.ShouldBe([.. Enumerable.Repeat(4_000m, 12)]);
        household.Lines.Single().StoredPlanned.ShouldBeNull();
        household.Totals.StoredNetPlanned.ShouldBeNull();
    }

    [Test]
    public void TheHouseholdEqualsTheSumOfThePreviewedMembers()
    {
        Fixture f = NewFixture();
        Proposal proposal = f.Budget.CreateProposal("Raise rates").Value;
        f.Budget.StageDatedChange(proposal.Id, f.Rates.Id, 6, Rand(5_000));
        PlanPreview preview = f.Budget.Preview([proposal.Id], May2027).Value;

        BudgetView anna = BudgetView.Personal(f.Budget, Anna, MemberActuals.None, preview);
        BudgetView ben = BudgetView.Personal(f.Budget, Ben, MemberActuals.None, preview);
        BudgetView household = BudgetView.Household([anna, ben]);

        household.Lines.Single().Planned[5].ShouldBe(5_000m);
        household.Lines.Single().StoredPlanned.ShouldNotBeNull()[5].ShouldBe(4_000m);
        household.Totals.NetPlanned[5].ShouldBe(anna.Totals.NetPlanned[5] + ben.Totals.NetPlanned[5]);
        household.Totals.StoredNetPlanned.ShouldNotBeNull()[5].ShouldBe(-4_000m);
    }

    [Test]
    public void ANewLineAProposalStagesAppearsInEachPayersViewByTheirShare()
    {
        Fixture f = NewFixture();
        Proposal proposal = f.Budget.CreateProposal("Gym").Value;
        ProposalChange gym = f.Budget.StageNewLine(
            proposal.Id,
            new NewLine(f.Rates.CategoryId, "Gym", LineDirection.Expense, LineType.Fixed, [new Payer(Anna, 60), new Payer(Ben, 40)], Beneficiary.Household),
            Members,
            NoTags).Value;
        f.Budget.StageDatedChange(proposal.Id, gym.NewLineId!.Value, 6, Rand(1_000)).IsSuccess.ShouldBeTrue();
        PlanPreview preview = f.Budget.Preview([proposal.Id], May2027).Value;

        BudgetView anna = BudgetView.Personal(f.Budget, Anna, MemberActuals.None, preview);
        BudgetView ben = BudgetView.Personal(f.Budget, Ben, MemberActuals.None, preview);
        BudgetView household = BudgetView.Household([anna, ben]);

        ViewLine annaGym = anna.Lines.Single(l => l.Name == "Gym");
        annaGym.Planned[5].ShouldBe(600m);
        annaGym.Planned[4].ShouldBe(0m);
        annaGym.StoredPlanned.ShouldNotBeNull().ShouldBe([.. Enumerable.Repeat(0m, 12)]);
        annaGym.ProposalId.ShouldBe(proposal.Id);
        annaGym.Actual.ShouldAllBe(a => a == null);
        ben.Lines.Single(l => l.Name == "Gym").Planned[5].ShouldBe(400m);
        household.Lines.Single(l => l.Name == "Gym").Planned[5].ShouldBe(1_000m);
        household.Lines.Single(l => l.Name == "Gym").ProposalId.ShouldBe(proposal.Id);
        anna.Totals.NetPlanned[5].ShouldBe(-2_600m);
        anna.Totals.StoredNetPlanned.ShouldNotBeNull()[5].ShouldBe(-2_000m);
        BudgetView.Personal(f.Budget, Anna, MemberActuals.None).Lines.ShouldNotContain(l => l.Name == "Gym");
    }

    [Test]
    public void APayslipLineAProposalChangesChangesTheMembersNetPayInThePreview()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Payslip payslip = budget.AddPayslip("Main job", Anna, Members).Value;
        Line earning = AddPayslipLine(budget, payslip, PayslipKind.Earning, "Salary");
        Line tax = AddPayslipLine(budget, payslip, PayslipKind.Tax, "PAYE");
        budget.Commit(1, [Amount(earning, 50_000), Amount(tax, 9_000)], January2027);
        Proposal proposal = budget.CreateProposal("Raise").Value;
        budget.StageDatedChange(proposal.Id, earning.Id, 7, Rand(51_000)).IsSuccess.ShouldBeTrue();
        PlanPreview preview = budget.Preview([proposal.Id], May2027).Value;

        BudgetView anna = BudgetView.Personal(budget, Anna, MemberActuals.None, preview);

        ViewPayslip view = anna.Payslips.Single();
        view.NetPay[5].ShouldBe(41_000m);
        view.NetPay[6].ShouldBe(42_000m);
        view.StoredNetPay.ShouldNotBeNull()[6].ShouldBe(41_000m);
        view.Lines.Single(l => l.Kind == PayslipKind.Earning).Line.Planned[6].ShouldBe(51_000m);
        view.Lines.Single(l => l.Kind == PayslipKind.Earning).Line.StoredPlanned.ShouldNotBeNull()[6].ShouldBe(50_000m);
        anna.Totals.NetPlanned[6].ShouldBe(42_000m);
        anna.Totals.StoredNetPlanned.ShouldNotBeNull()[6].ShouldBe(41_000m);
    }

    [Test]
    public void FrozenMonthsAreTheSameWithAndWithoutThePreview()
    {
        Fixture f = NewFixture();
        Proposal proposal = f.Budget.CreateProposal("Raise rates").Value;
        f.Budget.StageDatedChange(proposal.Id, f.Rates.Id, 2, Rand(5_000));
        PlanPreview preview = f.Budget.Preview([proposal.Id], May2027).Value;

        BudgetView plain = BudgetView.Personal(f.Budget, Anna, MemberActuals.None);
        BudgetView previewed = BudgetView.Personal(f.Budget, Anna, MemberActuals.None, preview);

        previewed.Lines.Single().Planned.Take(4).ShouldBe(plain.Lines.Single().Planned.Take(4));
        previewed.Totals.NetPlanned.Take(4).ShouldBe(plain.Totals.NetPlanned.Take(4));
        previewed.Totals.StoredNetPlanned.ShouldNotBeNull().Take(4).ShouldBe(plain.Totals.NetPlanned.Take(4));
        previewed.Lines.Single().Planned[4].ShouldBe(2_500m);
    }

    [Test]
    public void OnlyTheFirstOfTwoClashingProposalsShows()
    {
        Fixture f = NewFixture();
        Proposal first = f.Budget.CreateProposal("First").Value;
        Proposal second = f.Budget.CreateProposal("Second").Value;
        f.Budget.StageDatedChange(first.Id, f.Rates.Id, 6, Rand(5_000));
        f.Budget.StageDatedChange(second.Id, f.Rates.Id, 6, Rand(9_000));
        PlanPreview preview = f.Budget.Preview([first.Id, second.Id], May2027).Value;

        BudgetView anna = BudgetView.Personal(f.Budget, Anna, MemberActuals.None, preview);

        preview.Proposals[1].IsBlocked.ShouldBeTrue();
        anna.Lines.Single().Planned[5].ShouldBe(2_500m);
    }

    [Test]
    public void WithoutAPreviewNothingHasAStoredFigure()
    {
        Fixture f = NewFixture();

        BudgetView anna = BudgetView.Personal(f.Budget, Anna, MemberActuals.None);
        BudgetView household = BudgetView.Household([anna, BudgetView.Personal(f.Budget, Ben, MemberActuals.None)]);

        foreach (BudgetView view in new[] { anna, household })
        {
            view.Lines.ShouldAllBe(l => l.StoredPlanned == null && l.ProposalId == null);
            view.Totals.StoredIncomePlanned.ShouldBeNull();
            view.Totals.StoredExpensesPlanned.ShouldBeNull();
            view.Totals.StoredNetPlanned.ShouldBeNull();
        }
    }

    [Test]
    public void ARentalUnitsViewShowsItsPreviewedShareAndProfitWithTheStoredOnes()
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
        budget.Commit(1, [Amount(water, 3_000), Amount(recovery, 1_500)], January2027);
        budget.SetRentalShare(water.Id, Flat, 1, 30m, January2027, Units);
        Proposal proposal = budget.CreateProposal("Dearer water").Value;
        budget.StageDatedChange(proposal.Id, water.Id, 7, Rand(4_000));
        PlanPreview preview = budget.Preview([proposal.Id], May2027).Value;

        RentalView view = RentalView.Of(2027, Flat, budget.Lines, Actuals.None, May2027, budget.TriggerMonths, preview);

        view.Lines.Single(l => l.LineId == water.Id).Planned[6].ShouldBe(1_200m);
        view.Lines.Single(l => l.LineId == water.Id).StoredPlanned.ShouldNotBeNull()[6].ShouldBe(900m);
        view.Lines.Single(l => l.LineId == recovery.Id).StoredPlanned.ShouldBeNull();
        view.Months[6].ExpensesPlanned.ShouldBe(1_200m);
        view.Months[6].StoredExpensesPlanned.ShouldBe(900m);
        view.Months[6].ProfitPlanned.ShouldBe(300m);
        view.Months[6].StoredProfitPlanned.ShouldBe(600m);
        view.Months[6].StoredIncomePlanned.ShouldBeNull();
        view.Months[5].StoredProfitPlanned.ShouldBeNull();
        view.Months[0].ProfitPlanned.ShouldBe(RentalView.Of(2027, Flat, budget.Lines, Actuals.None, May2027, budget.TriggerMonths).Months[0].ProfitPlanned);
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

    private static Line AddPayslipLine(BudgetAggregate budget, Payslip payslip, PayslipKind kind, string name) => budget.AddLine(
        new NewLine(
            budget.Lines.Single(l => l.Id == payslip.NetPayLineId).CategoryId,
            name,
            kind is PayslipKind.Earning or PayslipKind.CompanyContribution ? LineDirection.Income : LineDirection.Expense,
            LineType.Fixed,
            [new Payer(payslip.OwnerId, 100)],
            Beneficiary.ForMember(payslip.OwnerId),
            TakesPayments: false,
            PayslipId: payslip.Id,
            PayslipKind: kind),
        Members,
        NoTags).Value;

    private static LineAmount Amount(Line line, decimal amount) => new(line.Id, Rand(amount));

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private sealed record Fixture(BudgetAggregate Budget, Line Rates);
}
