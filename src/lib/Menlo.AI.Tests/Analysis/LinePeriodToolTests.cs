using Menlo.AI.Analysis;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using System.Text.Json;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.AI.Tests.Analysis;

public sealed class LinePeriodToolTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly DateOnly January = new(2027, 1, 1);
    private static readonly DateOnly June = new(2027, 6, 1);

    [Test]
    public void TheAnswerHoldsTheMonthTablesFiguresForEachMonth()
    {
        (LinePeriodTool tool, _) = SetUp(spent: 1270m);

        JsonElement answer = Parse(tool.LineOverPeriod("L1", 1, 3));

        answer.GetProperty("status").GetString().ShouldBe("ok");
        answer.GetProperty("line").GetString().ShouldBe("L1");
        answer.GetProperty("name").GetString().ShouldBe("Rates");
        answer.GetProperty("canBeCut").GetBoolean().ShouldBeFalse();
        JsonElement months = answer.GetProperty("months");
        months.GetArrayLength().ShouldBe(3);
        months[1].GetProperty("planned").GetDecimal().ShouldBe(1000m);
        months[1].GetProperty("actual").GetDecimal().ShouldBe(1270m);
        months[1].GetProperty("variance").GetDecimal().ShouldBe(270m);
        months[1].GetProperty("band").GetString().ShouldBe("worse");
        months[1].GetProperty("state").GetString().ShouldBe("frozen");
    }

    [Test]
    public void ALineNotOfferedOrBadMonthsAreRefusedWithWhy()
    {
        (LinePeriodTool tool, _) = SetUp(spent: 1000m);

        JsonElement unknown = Parse(tool.LineOverPeriod("L9", 1, 3));
        JsonElement backwards = Parse(tool.LineOverPeriod("L1", 5, 3));

        unknown.GetProperty("status").GetString().ShouldBe("refused");
        unknown.GetProperty("message").GetString()!.ShouldContain("L9");
        backwards.GetProperty("status").GetString().ShouldBe("refused");
    }

    [Test]
    public void TheToolOffersOneFunction()
    {
        (LinePeriodTool tool, _) = SetUp(spent: 1000m);

        tool.Function.Name.ShouldBe("line_over_period");
    }

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    private static (LinePeriodTool Tool, BudgetAggregate Budget) SetUp(decimal spent)
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        Line rates = budget.AddLine(
            new NewLine(home.Id, "Rates", LineDirection.Expense, LineType.Fixed, [new Payer(Wilma, 100)], Beneficiary.Household, false),
            new HashSet<UserId> { Wilma },
            new HashSet<BeneficiaryTagId>()).Value;
        budget.Commit(1, [new LineAmount(rates.Id, Money.Create(1000, "ZAR").Value)], January);
        Actuals actuals = Actuals.From(
        [
            new ActualSplit(PaymentKind.ExpensePayment, 1, rates.Id, null, 1000m),
            new ActualSplit(PaymentKind.ExpensePayment, 2, rates.Id, null, spent)
        ]);

        return (new LinePeriodTool(budget, June, actuals, new Dictionary<string, LineId> { ["L1"] = rates.Id }), budget);
    }
}
