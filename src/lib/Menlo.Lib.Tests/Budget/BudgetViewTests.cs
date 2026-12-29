using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget;

/// <summary>
/// The personal views and the household view, with the current month pinned to May.
/// </summary>
public sealed class BudgetViewTests
{
    private static readonly UserId Anna = UserId.NewId();
    private static readonly UserId Ben = UserId.NewId();
    private static readonly DateOnly May2027 = new(2027, 5, 1);
    private static readonly HashSet<UserId> Members = [Anna, Ben];

    [Test]
    public void AMemberWhoPaidAllOfASharedLineShowsItAllAsActualAndTheOtherNothing()
    {
        (BudgetAggregate budget, Line rates) = NewBudgetWithSharedLine();
        MemberActuals actuals = MemberActuals.From([Payment(Anna, 5, rates, 4_000)]);

        BudgetView anna = BudgetView.Personal(budget, Anna, actuals);
        BudgetView ben = BudgetView.Personal(budget, Ben, actuals);
        BudgetView household = BudgetView.Household([anna, ben]);

        ItShouldShowAnnaR4000AgainstR2000();
        ItShouldShowBenR0AgainstR2000();
        ItShouldLeaveTheHouseholdUnchanged();

        void ItShouldShowAnnaR4000AgainstR2000() => anna.Lines.Single().ShouldSatisfyAllConditions(
            l => l.Actual[4].ShouldBe(4_000m),
            l => l.Planned[4].ShouldBe(2_000m));

        void ItShouldShowBenR0AgainstR2000() => ben.Lines.Single().ShouldSatisfyAllConditions(
            l => l.Actual[4].ShouldBe(0m),
            l => l.Planned[4].ShouldBe(2_000m));

        void ItShouldLeaveTheHouseholdUnchanged() => household.Lines.Single().ShouldSatisfyAllConditions(
            l => l.Actual[4].ShouldBe(4_000m),
            l => l.Planned[4].ShouldBe(4_000m));
    }

    [Test]
    public void ALineWithNothingRecordedStandsInSharedByWhoPays()
    {
        (BudgetAggregate budget, _) = NewBudgetWithSharedLine();

        BudgetView anna = BudgetView.Personal(budget, Anna, MemberActuals.None);
        BudgetView ben = BudgetView.Personal(budget, Ben, MemberActuals.None);

        anna.Lines.Single().Actual[4].ShouldBe(2_000m);
        ben.Lines.Single().Actual[4].ShouldBe(2_000m);
    }

    [Test]
    public void AnUnsortedSplitOnTheCategoryTurnsTheStandInOffAndCountsAsAnExpense()
    {
        (BudgetAggregate budget, Line rates) = NewBudgetWithSharedLine();
        MemberActuals actuals = MemberActuals.From(
            [new MemberSplit(Anna, new ActualSplit(PaymentKind.ExpensePayment, 5, null, rates.CategoryId, 300m))]);

        BudgetView anna = BudgetView.Personal(budget, Anna, actuals);

        anna.Lines.Single().Actual[4].ShouldBeNull();
        anna.Totals.ExpensesActual[4].ShouldBe(300m);
    }

    [Test]
    public void UnsortedIncomeCountsAsIncomeAndAnUnsortedRefundLowersTheExpenses()
    {
        (BudgetAggregate budget, Line rates) = NewBudgetWithSharedLine();
        MemberActuals actuals = MemberActuals.From(
        [
            new MemberSplit(Anna, new ActualSplit(PaymentKind.IncomePayment, 5, null, rates.CategoryId, 1_500m)),
            new MemberSplit(Anna, new ActualSplit(PaymentKind.ExpensePayment, 5, null, rates.CategoryId, 300m)),
            new MemberSplit(Anna, new ActualSplit(PaymentKind.Refund, 5, null, rates.CategoryId, 100m))
        ]);

        BudgetView household = BudgetView.Household([BudgetView.Personal(budget, Anna, actuals)]);

        household.Totals.IncomeActual[4].ShouldBe(1_500m);
        household.Totals.ExpensesActual[4].ShouldBe(200m);
        household.Totals.NetActual[4].ShouldBe(1_300m);
    }

    [Test]
    public void AViewGivesWhatItsMembersHaveUnsortedOnEachCategoryByKind()
    {
        (BudgetAggregate budget, Line rates) = NewBudgetWithSharedLine();
        MemberActuals actuals = MemberActuals.From(
        [
            new MemberSplit(Anna, new ActualSplit(PaymentKind.IncomePayment, 5, null, rates.CategoryId, 1_500m)),
            new MemberSplit(Anna, new ActualSplit(PaymentKind.ExpensePayment, 5, null, rates.CategoryId, 300m)),
            new MemberSplit(Anna, new ActualSplit(PaymentKind.Refund, 5, null, rates.CategoryId, 100m)),
            new MemberSplit(Ben, new ActualSplit(PaymentKind.ExpensePayment, 5, null, rates.CategoryId, 50m)),
            Payment(Ben, 6, rates, 4_000)
        ]);

        BudgetView anna = BudgetView.Personal(budget, Anna, actuals);
        BudgetView ben = BudgetView.Personal(budget, Ben, actuals);
        BudgetView household = BudgetView.Household([anna, ben]);

        ItShouldGive(anna, 1_500m, 200m);
        ItShouldGive(ben, null, 50m);
        ItShouldGive(household, 1_500m, 250m);

        void ItShouldGive(BudgetView view, decimal? income, decimal? expenses) => view.Unsorted.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            unsorted => unsorted.CategoryId.ShouldBe(rates.CategoryId),
            unsorted => unsorted.Income[4].ShouldBe(income),
            unsorted => unsorted.Expenses[4].ShouldBe(expenses),
            unsorted => unsorted.Income.Concat(unsorted.Expenses).Count(amount => amount is not null).ShouldBe(income is null ? 1 : 2));
    }

    [Test]
    public void WhoPaysChangesFromAMonthOnwards()
    {
        (BudgetAggregate budget, Line rates) = NewBudgetWithSharedLine();
        budget.SetPayers(rates.Id, 7, [new Payer(Ben, 100)], May2027, Members);

        BudgetView anna = BudgetView.Personal(budget, Anna, MemberActuals.None);
        BudgetView ben = BudgetView.Personal(budget, Ben, MemberActuals.None);

        anna.Lines.Single().Planned.Skip(4).Take(2).ShouldAllBe(p => p == 2_000m);
        anna.Lines.Single().Planned.Skip(6).ShouldAllBe(p => p == 0m);
        ben.Lines.Single().Planned.Skip(6).ShouldAllBe(p => p == 4_000m);
    }

    [Test]
    public void APayslipShowsItsTaxableIncomeAndNetPayAndCountsOnlyNetPayAsIncome()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Payslip payslip = budget.AddPayslip("Main job", Anna, Members).Value;
        Line earning = AddPayslipLine(budget, payslip, PayslipKind.Earning);
        Line contribution = AddPayslipLine(budget, payslip, PayslipKind.CompanyContribution);
        Line beforeTax = AddPayslipLine(budget, payslip, PayslipKind.DeductionBeforeTax);
        Line tax = AddPayslipLine(budget, payslip, PayslipKind.Tax);
        Line afterTax = AddPayslipLine(budget, payslip, PayslipKind.DeductionAfterTax);
        budget.Commit(5, [Amount(earning, 50_000), Amount(contribution, 4_000), Amount(beforeTax, 5_000), Amount(tax, 9_000), Amount(afterTax, 500)], May2027);

        BudgetView anna = BudgetView.Personal(budget, Anna, MemberActuals.None);
        BudgetView ben = BudgetView.Personal(budget, Ben, MemberActuals.None);

        ViewPayslip view = anna.Payslips.ShouldHaveSingleItem();
        view.TaxableIncome[4].ShouldBe(49_000m);
        view.NetPay[4].ShouldBe(35_500m);
        view.Lines.Count(l => l.IsNetPay).ShouldBe(1);
        anna.Totals.IncomePlanned[4].ShouldBe(35_500m);
        anna.Totals.ExpensesPlanned[4].ShouldBe(0m);
        anna.Totals.NetPlanned[4].ShouldBe(35_500m);
        anna.Lines.ShouldBeEmpty();
        ben.Payslips.ShouldBeEmpty();
    }

    [Test]
    public void APayslipLinesPlanStandsInAsItsActualAndNetPayTakesPayments()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Payslip payslip = budget.AddPayslip("Main job", Anna, Members).Value;
        Line earning = AddPayslipLine(budget, payslip, PayslipKind.Earning);
        budget.Commit(5, [Amount(earning, 10_000)], May2027);
        Line netPay = budget.Lines.Single(l => l.Id == payslip.NetPayLineId);
        MemberActuals actuals = MemberActuals.From([Payment(Anna, 5, netPay, 10_200, PaymentKind.IncomePayment)]);

        ViewPayslip view = BudgetView.Personal(budget, Anna, actuals).Payslips.Single();

        view.Lines.Single(l => !l.IsNetPay).Line.Actual[4].ShouldBe(10_000m);
        view.Lines.Single(l => l.IsNetPay).Line.Actual[4].ShouldBe(10_200m);
    }

    [Test]
    public void TheHouseholdViewAddsUpNetPayAndOtherIncomeNotGross()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Payslip annas = budget.AddPayslip("Anna", Anna, Members).Value;
        Payslip bens = budget.AddPayslip("Ben", Ben, Members).Value;
        Line annaGross = AddPayslipLine(budget, annas, PayslipKind.Earning);
        Line annaTax = AddPayslipLine(budget, annas, PayslipKind.Tax);
        Line benGross = AddPayslipLine(budget, bens, PayslipKind.Earning);
        Line locum = AddIncomeLine(budget, annas, "Locum", Ben);
        budget.Commit(5, [Amount(annaGross, 50_000), Amount(annaTax, 10_000), Amount(benGross, 20_000), Amount(locum, 5_000)], May2027);

        BudgetView household = BudgetView.Household(
            [BudgetView.Personal(budget, Anna, MemberActuals.None), BudgetView.Personal(budget, Ben, MemberActuals.None)]);

        household.Totals.IncomePlanned[4].ShouldBe(40_000m + 20_000m + 5_000m);
        household.Payslips.Count.ShouldBe(2);
    }

    private static (BudgetAggregate Budget, Line Rates) NewBudgetWithSharedLine()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        Line rates = budget.AddLine(
            new NewLine(
                home.Id,
                "Rates",
                LineDirection.Expense,
                LineType.Fixed,
                [new Payer(Anna, 50), new Payer(Ben, 50)],
                Beneficiary.Household),
            Members,
            new HashSet<BeneficiaryTagId>()).Value;
        budget.Commit(5, [Amount(rates, 4_000)], May2027);

        return (budget, rates);
    }

    private static Line AddPayslipLine(BudgetAggregate budget, Payslip payslip, PayslipKind kind) => budget.AddLine(
        new NewLine(
            budget.Lines.Single(l => l.Id == payslip.NetPayLineId).CategoryId,
            $"{kind} of {payslip.Name}",
            kind is PayslipKind.Earning or PayslipKind.CompanyContribution ? LineDirection.Income : LineDirection.Expense,
            LineType.Fixed,
            [new Payer(payslip.OwnerId, 100)],
            Beneficiary.ForMember(payslip.OwnerId),
            TakesPayments: false,
            PayslipId: payslip.Id,
            PayslipKind: kind),
        Members,
        new HashSet<BeneficiaryTagId>()).Value;

    private static Line AddIncomeLine(BudgetAggregate budget, Payslip near, string name, UserId payer) => budget.AddLine(
        new NewLine(
            budget.Lines.Single(l => l.Id == near.NetPayLineId).CategoryId,
            name,
            LineDirection.Income,
            LineType.Variable,
            [new Payer(payer, 100)],
            Beneficiary.ForMember(payer)),
        Members,
        new HashSet<BeneficiaryTagId>()).Value;

    private static LineAmount Amount(Line line, decimal amount) => new(line.Id, Money.Create(amount, "ZAR").Value);

    private static MemberSplit Payment(UserId by, int month, Line line, decimal amount, PaymentKind kind = PaymentKind.ExpensePayment) =>
        new(by, new ActualSplit(kind, month, line.Id, null, amount));
}
