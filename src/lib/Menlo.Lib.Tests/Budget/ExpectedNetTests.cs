using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget;

/// <summary>
/// What the household's May is heading for, with the current month pinned to May.
/// </summary>
public sealed class ExpectedNetTests
{
    private const int May = 5;

    private static readonly UserId Anna = UserId.NewId();
    private static readonly UserId Ben = UserId.NewId();
    private static readonly DateOnly May2027 = new(2027, May, 1);
    private static readonly HashSet<UserId> Members = [Anna, Ben];

    [Test]
    [Arguments(200, 3_000)]
    [Arguments(3_000, 3_000)]
    [Arguments(3_600, 3_600)]
    public void ALineCountsAsItsPlanOrWhatIsRecordedWhicheverIsLarger(int recorded, int counted)
    {
        Plan plan = new();
        Line food = plan.Expense("Groceries", "Food", 3_000);
        Line salary = plan.Income("Work", "Side job", 3_000);

        plan.Net(Paid(food, recorded)).Expected.ShouldBe(3_000 - counted);
        plan.Net(Received(salary, recorded)).Expected.ShouldBe(counted - 3_000);
    }

    [Test]
    public void ALineMarkedNothingThisMonthCountsAsWhatIsRecorded()
    {
        Plan plan = new();
        Line garden = plan.Expense("Home", "Garden", 1_000);

        ExpectedNet marked = plan.Net(Paid(garden, 0));
        ExpectedNet paidLater = plan.Net(Paid(garden, 0), Paid(garden, 400));

        marked.ShouldSatisfyAllConditions(
            net => net.Planned.ShouldBe(-1_000),
            net => net.Expected.ShouldBe(0),
            net => net.Effects.ShouldBe([new NetEffect("Garden", 1_000)]));
        paidLater.Expected.ShouldBe(-400);
    }

    [Test]
    public void APaymentAndItsFullRefundStillCountAsThePlan()
    {
        Plan plan = new();
        Line garden = plan.Expense("Home", "Garden", 1_000);

        plan.Net(Paid(garden, 400), Refunded(garden, 400)).Expected.ShouldBe(-1_000);
    }

    [Test]
    public void UnsortedPaymentsUseUpWhatIsLeftOfTheirCategorysPlanFirst()
    {
        Plan plan = new();
        Line food = plan.Expense("Groceries", "Food", 3_000);
        plan.Expense("Groceries", "Cleaning", 500);

        ExpectedNet within = plan.Net(Unsorted(food, 1_000));
        ExpectedNet over = plan.Net(Paid(food, 3_600), Unsorted(food, 800));

        ItShouldAddNothingWhileThePlanCoversThem();
        ItShouldAddTheOverspendAndWhatGoesOver();

        void ItShouldAddNothingWhileThePlanCoversThem()
        {
            within.Expected.ShouldBe(-3_500);
            within.Effects.ShouldBeEmpty();
        }

        // R600 over on Food, and the R300 of the unsorted that Cleaning's R500 doesn't cover
        void ItShouldAddTheOverspendAndWhatGoesOver()
        {
            over.Difference.ShouldBe(-900);
            over.Effects.ShouldBe([new NetEffect("Groceries", -900)]);
        }
    }

    [Test]
    public void AnUnsortedRefundAddsNothing()
    {
        Plan plan = new();
        Line food = plan.Expense("Groceries", "Food", 3_000);
        ActualSplit refund = new(PaymentKind.Refund, May, null, food.CategoryId, 300);

        plan.Net(refund).Expected.ShouldBe(-3_000);
        plan.Net(Paid(food, 3_600), refund).Expected.ShouldBe(-3_600);
    }

    [Test]
    public void UnsortedPaymentsDoNotUseUpALineMarkedNothingThisMonth()
    {
        Plan plan = new();
        Line food = plan.Expense("Groceries", "Food", 1_000);

        plan.Net(Paid(food, 0), Unsorted(food, 300)).Expected.ShouldBe(-300);
    }

    [Test]
    public void UnsortedIncomeUsesUpThePlannedIncomeAndThenAddsToTheMonth()
    {
        Plan plan = new();
        Line sideJob = plan.Income("Work", "Side job", 2_000);

        plan.Net(UnsortedIncome(sideJob, 1_500)).Expected.ShouldBe(2_000);
        plan.Net(UnsortedIncome(sideJob, 2_700)).Effects.ShouldBe([new NetEffect("Work", 700)]);
    }

    [Test]
    public void AMonthPlannedBelowZeroThatIsGoingToPlanIsOnPlan()
    {
        Plan plan = new();
        Line salary = plan.Income("Work", "Side job", 1_000);
        plan.Expense("Home", "Holiday", 3_000);

        ExpectedNet net = plan.Net(Received(salary, 1_000));

        net.Planned.ShouldBe(-2_000);
        net.Expected.ShouldBe(-2_000);
        net.Band.ShouldBe(VarianceBand.OnPlan);
    }

    // The plan is a net of R5 000, so on plan is within R250 and well worse is more than R1 000
    [Test]
    [Arguments(250, "OnPlan")]
    [Arguments(251, "Worse")]
    [Arguments(1_000, "Worse")]
    [Arguments(1_001, "WellWorse")]
    public void AnOverspendIsJudgedAgainstThePlannedNet(int over, string band)
    {
        Plan plan = new();
        plan.Income("Work", "Side job", 6_000);
        Line food = plan.Expense("Groceries", "Food", 1_000);

        plan.Net(Paid(food, 1_000 + over)).Band.Name.ShouldBe(band);
    }

    [Test]
    [Arguments(250, "OnPlan")]
    [Arguments(251, "Better")]
    public void MoreIncomeIsJudgedAgainstThePlannedNet(int more, string band)
    {
        Plan plan = new();
        Line sideJob = plan.Income("Work", "Side job", 5_000);

        plan.Net(Received(sideJob, 5_000 + more)).Band.Name.ShouldBe(band);
    }

    [Test]
    public void TheEffectsAddUpToTheDifferenceLargestFirst()
    {
        Plan plan = new();
        Line sideJob = plan.Income("Work", "Side job", 5_000);
        Line food = plan.Expense("Groceries", "Food", 3_000);
        plan.Expense("Groceries", "Cleaning", 500);
        Line fuel = plan.Expense("Car", "Fuel", 1_000);
        Line garden = plan.Expense("Home", "Garden", 400);
        plan.Expense("Home", "Rates", 900);

        ExpectedNet net = plan.Net(
            Received(sideJob, 5_050), Paid(food, 3_600), Unsorted(food, 800), Paid(fuel, 1_150.25m), Paid(garden, 0), Paid(fuel, 9_000, month: 4));

        net.Effects.ShouldBe(
        [
            new NetEffect("Groceries", -900),
            new NetEffect("Garden", 400),
            new NetEffect("Fuel", -150.25m),
            new NetEffect("Side job", 50)
        ]);
        net.Effects.Sum(effect => effect.Amount).ShouldBe(net.Difference);
        net.Difference.ShouldBe(-600.25m);
    }

    [Test]
    public void OnlyNetPayCountsFromAPayslip()
    {
        Plan plan = new();
        Line netPay = plan.Payslip(gross: 20_000);

        plan.Net().ShouldSatisfyAllConditions(net => net.Planned.ShouldBe(20_000), net => net.Effects.ShouldBeEmpty());
        plan.Net(Received(netPay, 20_500)).Effects.ShouldBe([new NetEffect(netPay.Name, 500)]);
    }

    private static ActualSplit Paid(Line line, decimal amount, int month = May) =>
        new(PaymentKind.ExpensePayment, month, line.Id, null, amount);

    private static ActualSplit Received(Line line, decimal amount) => new(PaymentKind.IncomePayment, May, line.Id, null, amount);

    private static ActualSplit Refunded(Line line, decimal amount) => new(PaymentKind.Refund, May, line.Id, null, amount);

    private static ActualSplit Unsorted(Line inCategoryOf, decimal amount) =>
        new(PaymentKind.ExpensePayment, May, null, inCategoryOf.CategoryId, amount);

    private static ActualSplit UnsortedIncome(Line inCategoryOf, decimal amount) =>
        new(PaymentKind.IncomePayment, May, null, inCategoryOf.CategoryId, amount);

    // A budget whose lines plan their amount from May, the expenses shared equally by both members
    private sealed class Plan
    {
        private readonly BudgetAggregate _budget = BudgetAggregate.Create(2027).Value;

        public Line Expense(string category, string name, decimal planned) =>
            Add(category, name, LineDirection.Expense, planned, [new Payer(Anna, 50), new Payer(Ben, 50)], Beneficiary.Household);

        public Line Income(string category, string name, decimal planned) =>
            Add(category, name, LineDirection.Income, planned, [new Payer(Anna, 100)], Beneficiary.ForMember(Anna));

        public Line Payslip(decimal gross)
        {
            Payslip payslip = _budget.AddPayslip("Main job", Anna, Members).Value;
            Line netPay = _budget.Lines.Single(line => line.Id == payslip.NetPayLineId);
            Line earning = _budget.AddLine(
                new NewLine(
                    netPay.CategoryId,
                    "Salary",
                    LineDirection.Income,
                    LineType.Fixed,
                    [new Payer(Anna, 100)],
                    Beneficiary.ForMember(Anna),
                    TakesPayments: false,
                    PayslipId: payslip.Id,
                    PayslipKind: PayslipKind.Earning),
                Members,
                new HashSet<BeneficiaryTagId>()).Value;
            Commit(earning, gross);
            return netPay;
        }

        // Ben makes every payment: whose they are makes no difference to the household
        public ExpectedNet Net(params ActualSplit[] splits)
        {
            MemberActuals actuals = MemberActuals.From(splits.Select(split => new MemberSplit(Ben, split)));
            BudgetView household = BudgetView.Household(
                [BudgetView.Personal(_budget, Anna, actuals), BudgetView.Personal(_budget, Ben, actuals)]);

            return ExpectedNet.ForHousehold(household, _budget.Categories, actuals.Household, May);
        }

        private Line Add(string category, string name, LineDirection direction, decimal planned, Payer[] payers, Beneficiary beneficiary)
        {
            Category held = _budget.Categories.SingleOrDefault(c => c.Name == category) ?? _budget.AddCategory(category, null).Value;
            Line line = _budget.AddLine(
                new NewLine(held.Id, name, direction, LineType.Variable, payers, beneficiary),
                Members,
                new HashSet<BeneficiaryTagId>()).Value;
            Commit(line, planned);
            return line;
        }

        private void Commit(Line line, decimal amount) =>
            _budget.Commit(May, [new LineAmount(line.Id, Money.Create(amount, "ZAR").Value)], May2027).IsSuccess.ShouldBeTrue();
    }
}
