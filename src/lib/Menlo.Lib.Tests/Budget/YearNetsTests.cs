using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget;

/// <summary>
/// The whole-year view: every member's net and the household's, read from the views.
/// </summary>
public sealed class YearNetsTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly UserId Pieter = UserId.NewId();
    private static readonly DateOnly January = new(2027, 1, 1);
    private static readonly DateOnly June = new(2027, 6, 1);

    [Test]
    public void EachNetIsTheNetOfTheViewItComesFrom()
    {
        BudgetAggregate budget = SetUp();
        Dictionary<UserId, string> members = new() { [Wilma] = "Wilma", [Pieter] = "Pieter" };

        YearNets year = YearNets.Read(budget, June, MemberActuals.None, members);

        year.Year.ShouldBe(2027);
        year.FirstOpenMonth.ShouldBe(6);
        year.Nets.Select(n => n.Name).ShouldBe(["Pieter", "Wilma", "Household"]);
        BudgetView wilma = BudgetView.Personal(budget, Wilma, MemberActuals.None);
        BudgetView pieter = BudgetView.Personal(budget, Pieter, MemberActuals.None);
        year.Nets[1].Planned.ShouldBe(wilma.Totals.NetPlanned);
        year.Nets[0].Planned.ShouldBe(pieter.Totals.NetPlanned);
        year.Nets[2].Planned.ShouldBe(BudgetView.Household([wilma, pieter]).Totals.NetPlanned);
        year.Nets[2].Actual.ShouldBe(BudgetView.Household([wilma, pieter]).Totals.NetActual);
        year.Nets.ShouldAllBe(n => n.Planned.Count == 12 && n.Actual.Count == 12);
    }

    [Test]
    public void ANegativeNetNamesTheFirstOpenMonthItGoesBelowZeroIn()
    {
        BudgetAggregate budget = SetUp();
        Dictionary<UserId, string> members = new() { [Wilma] = "Wilma", [Pieter] = "Pieter" };

        YearNets year = YearNets.Read(budget, June, MemberActuals.None, members);

        year.Nets.Single(n => n.Name == "Pieter").FirstNegativeMonth.ShouldBe(6);
        year.Nets.Single(n => n.Name == "Wilma").FirstNegativeMonth.ShouldBeNull();
        year.Nets.Single(n => n.Name == YearNets.HouseholdName).FirstNegativeMonth.ShouldBeNull();
    }

    // Wilma earns 9000 and pays 4000 of the bond; Pieter pays the other 4000 with no income
    private static BudgetAggregate SetUp()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        HashSet<UserId> members = [Wilma, Pieter];

        Line Add(string name, LineDirection direction, params Payer[] payers) => budget.AddLine(
            new NewLine(home.Id, name, direction, LineType.Fixed, payers, Beneficiary.Household, false),
            members,
            new HashSet<BeneficiaryTagId>()).Value;

        Line salary = Add("Salary", LineDirection.Income, new Payer(Wilma, 100));
        Line bond = Add("Bond", LineDirection.Expense, new Payer(Wilma, 50), new Payer(Pieter, 50));
        budget.Commit(
            1,
            [new LineAmount(salary.Id, Rand(9000)), new LineAmount(bond.Id, Rand(8000))],
            January);

        return budget;
    }

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;
}
