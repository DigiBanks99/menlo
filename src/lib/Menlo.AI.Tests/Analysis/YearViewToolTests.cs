using Menlo.AI.Analysis;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using System.Text.Json;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.AI.Tests.Analysis;

public sealed class YearViewToolTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly UserId Pieter = UserId.NewId();
    private static readonly DateOnly June = new(2027, 6, 1);

    [Test]
    public void TheToolOffersOneFunctionAndAnswersWithEveryNetFromTheViews()
    {
        (YearViewTool tool, BudgetAggregate budget, Dictionary<UserId, string> members) = SetUp();

        JsonElement answer = JsonDocument.Parse(tool.WholeYear()).RootElement;

        tool.Function.Name.ShouldBe("whole_year");
        answer.GetProperty("status").GetString().ShouldBe("ok");
        answer.GetProperty("year").GetInt32().ShouldBe(2027);
        answer.GetProperty("firstOpenMonth").GetInt32().ShouldBe(6);
        YearNets expected = YearNets.Read(budget, June, MemberActuals.None, members);
        JsonElement[] nets = [.. answer.GetProperty("nets").EnumerateArray()];
        nets.Select(n => n.GetProperty("net").GetString()).ShouldBe(["Pieter", "Wilma", "Household"]);
        for (int i = 0; i < nets.Length; i++)
        {
            nets[i].GetProperty("planned").EnumerateArray().Select(m => m.GetDecimal()).ShouldBe(expected.Nets[i].Planned);
            nets[i].GetProperty("actual").EnumerateArray().Select(m => m.GetDecimal()).ShouldBe(expected.Nets[i].Actual);
        }
    }

    [Test]
    public void ANetBelowZeroNamesTheFirstMonthAndOthersLeaveItOut()
    {
        (YearViewTool tool, _, _) = SetUp();

        JsonElement[] nets = [.. JsonDocument.Parse(tool.WholeYear()).RootElement.GetProperty("nets").EnumerateArray()];

        nets.Single(n => n.GetProperty("net").GetString() == "Pieter").GetProperty("firstNegativeMonth").GetInt32().ShouldBe(6);
        nets.Single(n => n.GetProperty("net").GetString() == "Wilma").TryGetProperty("firstNegativeMonth", out _).ShouldBeFalse();
    }

    private static (YearViewTool, BudgetAggregate, Dictionary<UserId, string>) SetUp()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        HashSet<UserId> ids = [Wilma, Pieter];

        Line Add(string name, LineDirection direction, params Payer[] payers) => budget.AddLine(
            new NewLine(home.Id, name, direction, LineType.Fixed, payers, Beneficiary.Household, false),
            ids,
            new HashSet<BeneficiaryTagId>()).Value;

        Line salary = Add("Salary", LineDirection.Income, new Payer(Wilma, 100));
        Line bond = Add("Bond", LineDirection.Expense, new Payer(Wilma, 50), new Payer(Pieter, 50));
        budget.Commit(
            1,
            [new LineAmount(salary.Id, Money.Create(9000, "ZAR").Value), new LineAmount(bond.Id, Money.Create(8000, "ZAR").Value)],
            new DateOnly(2027, 1, 1));

        Dictionary<UserId, string> members = new() { [Wilma] = "Wilma", [Pieter] = "Pieter" };
        return (new YearViewTool(budget, June, MemberActuals.None, members), budget, members);
    }
}
