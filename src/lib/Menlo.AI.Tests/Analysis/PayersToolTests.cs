using Menlo.AI.Analysis;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using System.Text.Json;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.AI.Tests.Analysis;

public sealed class PayersToolTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly UserId Pieter = UserId.NewId();
    private static readonly UserId Sanet = UserId.NewId();
    private static readonly DateOnly June = new(2027, 6, 1);

    [Test]
    public void TheToolAnswersWithThePayersTheirSharesAndTheMembersWhoCouldTakeOver()
    {
        (PayersTool tool, _) = SetUp();

        JsonElement answer = JsonDocument.Parse(tool.LinePayers("L1")).RootElement;

        tool.Function.Name.ShouldBe("line_payers");
        answer.GetProperty("status").GetString().ShouldBe("ok");
        answer.GetProperty("line").GetString().ShouldBe("L1");
        answer.GetProperty("name").GetString().ShouldBe("Bond");
        answer.GetProperty("direction").GetString().ShouldBe("Expense");
        answer.GetProperty("fromMonth").GetInt32().ShouldBe(6);
        answer.GetProperty("payers").EnumerateArray()
            .Select(p => (p.GetProperty("member").GetString(), p.GetProperty("percent").GetInt32()))
            .ShouldBe([("Wilma", 50), ("Pieter", 50)]);
        answer.GetProperty("couldTakeOver").EnumerateArray().Select(m => m.GetString()).ShouldBe(["Sanet"]);
        answer.GetProperty("laterChanges").GetArrayLength().ShouldBe(0);
    }

    [Test]
    public void AChangeOfWhoPaysFromAFutureMonthIsListedAndOneInThePastIsNot()
    {
        (PayersTool tool, BudgetAggregate budget) = SetUp();
        Line bond = budget.Lines.Single();
        HashSet<UserId> members = [Wilma, Pieter, Sanet];
        budget.SetPayers(bond.Id, 9, [new Payer(Sanet, 100)], new DateOnly(2027, 1, 1), members).IsSuccess.ShouldBeTrue();

        JsonElement answer = JsonDocument.Parse(tool.LinePayers(" L1 ")).RootElement;

        JsonElement change = answer.GetProperty("laterChanges").EnumerateArray().Single();
        change.GetProperty("fromMonth").GetInt32().ShouldBe(9);
        change.GetProperty("payers").EnumerateArray().Single().GetProperty("member").GetString().ShouldBe("Sanet");
        answer.GetProperty("payers").GetArrayLength().ShouldBe(2);
    }

    [Test]
    public void ALineThatWasNotOfferedIsAnError()
    {
        (PayersTool tool, _) = SetUp();

        JsonElement answer = JsonDocument.Parse(tool.LinePayers("L9")).RootElement;

        answer.GetProperty("status").GetString().ShouldBe("error");
        answer.GetProperty("message").GetString()!.ShouldContain("L9");
    }

    private static (PayersTool, BudgetAggregate) SetUp()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        Line bond = budget.AddLine(
            new NewLine(home.Id, "Bond", LineDirection.Expense, LineType.Fixed, [new Payer(Wilma, 50), new Payer(Pieter, 50)], Beneficiary.Household, false),
            new HashSet<UserId> { Wilma, Pieter, Sanet },
            new HashSet<BeneficiaryTagId>()).Value;

        Dictionary<UserId, string> members = new() { [Wilma] = "Wilma", [Pieter] = "Pieter", [Sanet] = "Sanet" };
        PayersTool tool = new(budget, June, new Dictionary<string, LineId> { ["L1"] = bond.Id }, members);
        return (tool, budget);
    }
}
