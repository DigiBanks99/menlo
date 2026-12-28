using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget;

/// <summary>
/// What the household's May is heading for, and each member's part of it, with the current month pinned to May.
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
        ActualSplit refund = UnsortedRefund(food, 300);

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

    // Electricity is R1 000, shared equally
    [Test]
    [Arguments(0, 500, 500)]
    [Arguments(1_000, 1_000, 0)]
    [Arguments(200, 600, 400)]
    [Arguments(1_200, 1_200, 0)]
    public void AMemberCountsWhatTheyPaidAndTheirShareOfWhatIsStillToCome(int annaPaid, int anna, int ben)
    {
        Plan plan = new();
        Line electricity = plan.Expense("Home", "Electricity", 1_000);
        MemberSplit[] splits = annaPaid == 0 ? [] : [By(Anna, Paid(electricity, annaPaid))];

        plan.Net(Anna, splits).ShouldSatisfyAllConditions(
            net => net.Planned.ShouldBe(-500),
            net => net.Expected.ShouldBe(-anna));
        plan.Net(Ben, splits).Expected.ShouldBe(-ben);
        plan.Household(splits).Expected.ShouldBe(-anna - ben);
    }

    [Test]
    public void ALineMarkedNothingThisMonthHasNothingStillToComeForAnyMember()
    {
        Plan plan = new();
        Line electricity = plan.Expense("Home", "Electricity", 1_000);
        MemberSplit marked = By(Anna, Paid(electricity, 0));

        plan.Net(Anna, marked).Expected.ShouldBe(0);
        plan.Net(Ben, marked).Effects.ShouldBe([new NetEffect("Electricity", 500)]);
        plan.Net(Anna, marked, By(Anna, Paid(electricity, 200))).Expected.ShouldBe(-200);
        plan.Net(Ben, marked, By(Anna, Paid(electricity, 200))).Expected.ShouldBe(0);
    }

    [Test]
    public void ALineOnlyOneMemberPaysLeavesTheOthersNetAlone()
    {
        Plan plan = new();
        Line phone = plan.Expense("Home", "Phone", 600, anna: 100);
        MemberSplit paid = By(Anna, Paid(phone, 900));

        plan.Net(Anna, paid).Difference.ShouldBe(-300);
        plan.Net(Ben, paid).ShouldSatisfyAllConditions(
            net => net.Planned.ShouldBe(0),
            net => net.Expected.ShouldBe(0),
            net => net.Effects.ShouldBeEmpty());
    }

    // R900 is left of the category after Anna's unsorted R600: R600 of it on Food and R300 on Cleaning
    [Test]
    public void WhatUnsortedPaymentsLeaveOfAPlanIsSharedInProportionToWhatIsLeftOnEachLine()
    {
        Plan plan = new();
        Line food = plan.Expense("Groceries", "Food", 1_000);
        plan.Expense("Groceries", "Cleaning", 500, anna: 100);
        MemberSplit unsorted = By(Anna, Unsorted(food, 600));

        plan.Net(Anna, unsorted).Expected.ShouldBe(-600 - 300 - 300);
        plan.Net(Ben, unsorted).Expected.ShouldBe(-300);
        plan.Household(unsorted).Expected.ShouldBe(-1_500);
    }

    // Nothing is left on Food, so the household doesn't count the refund, and neither does who got it
    [Test]
    public void AnUnsortedRefundWithNothingStillToComeAddsNothingForWhoGotIt()
    {
        Plan plan = new();
        Line food = plan.Expense("Groceries", "Food", 1_000);
        MemberSplit[] splits = [By(Ben, Paid(food, 1_000)), By(Anna, UnsortedRefund(food, 300))];

        plan.Net(Anna, splits).Expected.ShouldBe(0);
        plan.Net(Ben, splits).Expected.ShouldBe(-1_000);
        plan.Household(splits).Expected.ShouldBe(-1_000);
    }

    [Test]
    public void TheMembersAddUpToTheHousehold()
    {
        Plan plan = new();
        Line sideJob = plan.Income("Work", "Side job", 5_000);
        Line food = plan.Expense("Groceries", "Food", 3_333.33m, anna: 33);
        plan.Expense("Groceries", "Cleaning", 499.99m, anna: 70);
        Line snacks = plan.Expense("Groceries", "Snacks", 0, anna: 70);
        Line fuel = plan.Expense("Car", "Fuel", 1_000.01m, anna: 12);
        Line garden = plan.Expense("Home", "Garden", 400);
        Line rates = plan.Expense("Home", "Rates", 900);
        Line toys = plan.Expense("Children", "Toys", 100);
        MemberSplit[] everything =
        [
            By(Anna, UnsortedIncome(sideJob, 5_050.05m)),
            By(Anna, Paid(food, 1_234.56m)),
            By(Ben, Paid(food, 78.90m)),
            By(Ben, Unsorted(food, 777.77m)),
            By(Anna, UnsortedRefund(food, 100.10m)),
            By(Ben, Refunded(snacks, 55.55m)),
            By(Ben, Paid(fuel, 1_300.30m)),
            By(Anna, Refunded(fuel, 450.45m)),
            By(Ben, Paid(garden, 0)),
            By(Ben, Paid(rates, 1_000)),
            By(Anna, Paid(toys, 150)),
            By(Anna, Unsorted(toys, 40)),
            By(Ben, UnsortedRefund(toys, 90))
        ];

        for (int count = 0; count <= everything.Length; count++)
        {
            MemberSplit[] splits = everything[..count];
            ExpectedNet anna = plan.Net(Anna, splits);
            ExpectedNet ben = plan.Net(Ben, splits);
            ExpectedNet household = plan.Household(splits);

            (anna.Planned + ben.Planned).ShouldBe(household.Planned);
            (anna.Expected + ben.Expected).ShouldBe(household.Expected, 0.000001m, $"after {count} payments");
        }
    }

    private static MemberSplit By(UserId member, ActualSplit split) => new(member, split);

    private static ActualSplit Paid(Line line, decimal amount, int month = May) =>
        new(PaymentKind.ExpensePayment, month, line.Id, null, amount);

    private static ActualSplit Received(Line line, decimal amount) => new(PaymentKind.IncomePayment, May, line.Id, null, amount);

    private static ActualSplit Refunded(Line line, decimal amount) => new(PaymentKind.Refund, May, line.Id, null, amount);

    private static ActualSplit Unsorted(Line inCategoryOf, decimal amount) =>
        new(PaymentKind.ExpensePayment, May, null, inCategoryOf.CategoryId, amount);

    private static ActualSplit UnsortedRefund(Line inCategoryOf, decimal amount) =>
        new(PaymentKind.Refund, May, null, inCategoryOf.CategoryId, amount);

    private static ActualSplit UnsortedIncome(Line inCategoryOf, decimal amount) =>
        new(PaymentKind.IncomePayment, May, null, inCategoryOf.CategoryId, amount);

    // A budget whose lines plan their amount from May, the expenses shared equally by both members unless a test says otherwise
    private sealed class Plan
    {
        private readonly BudgetAggregate _budget = BudgetAggregate.Create(2027).Value;

        public Line Expense(string category, string name, decimal planned, int anna = 50) =>
            Add(category, name, LineDirection.Expense, planned, anna == 100 ? [new Payer(Anna, 100)] : [new Payer(Anna, anna), new Payer(Ben, 100 - anna)], Beneficiary.Household);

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
        public ExpectedNet Net(params ActualSplit[] splits) => Household([.. splits.Select(split => By(Ben, split))]);

        public ExpectedNet Household(params MemberSplit[] splits)
        {
            MemberActuals actuals = MemberActuals.From(splits);
            return ExpectedNet.ForHousehold(HouseholdView(actuals), _budget.Categories, actuals.Household, May);
        }

        public ExpectedNet Net(UserId member, params MemberSplit[] splits)
        {
            MemberActuals actuals = MemberActuals.From(splits);
            return ExpectedNet.ForMember(BudgetView.Personal(_budget, member, actuals), HouseholdView(actuals), _budget, actuals, May);
        }

        private BudgetView HouseholdView(MemberActuals actuals) => BudgetView.Household(
            [BudgetView.Personal(_budget, Anna, actuals), BudgetView.Personal(_budget, Ben, actuals)]);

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
