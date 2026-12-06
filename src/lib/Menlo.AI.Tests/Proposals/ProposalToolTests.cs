using Menlo.AI.Proposals;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.Extensions.AI;
using System.Text.Json;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.AI.Tests.Proposals;

public sealed class ProposalToolTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly DateOnly January = new(2027, 1, 1);
    private static readonly DateOnly June = new(2027, 6, 1);

    [Test]
    public void ACutIsAnsweredWithTheBandsAndNetsFromTheCheck()
    {
        ProposalTool tool = SetUp();

        JsonElement answer = Parse(tool.CutLine("L1", 6, 5000m, "Food has room."));

        answer.GetProperty("status").GetString().ShouldBe("accepted");
        answer.GetProperty("candidatesLeft").GetInt32().ShouldBe(2);
        answer.GetProperty("line").GetProperty("line").GetString().ShouldBe("L1");
        answer.GetProperty("line").GetProperty("plannedAfter").GetDecimal().ShouldBe(5000m);
        answer.GetProperty("everyNetAtOrAboveZero").GetBoolean().ShouldBeTrue();
        JsonElement household = answer.GetProperty("nets").EnumerateArray().Single(n => n.GetProperty("net").GetString() == "Household");
        household.GetProperty("planned")[5].GetDecimal().ShouldBe(500m);
    }

    [Test]
    public void ARefusalTellsTheAgentWhyAndALineItWasNotOfferedIsRefused()
    {
        ProposalTool tool = SetUp();

        JsonElement notCuttable = Parse(tool.CutLine("L2", 6, 3000m, "Insurance."));
        JsonElement unknown = Parse(tool.FollowLine("L9", 6, 3000m, "Nothing."));

        notCuttable.GetProperty("status").GetString().ShouldBe("refused");
        notCuttable.GetProperty("reason").GetString().ShouldBe("notMarkedCanBeCut");
        notCuttable.GetProperty("message").GetString()!.ShouldContain("Insurance");
        unknown.GetProperty("reason").GetString().ShouldBe("unknownLine");
    }

    [Test]
    public void TheToolOffersThreeFunctionsAndAFourthSuggestionIsRefused()
    {
        ProposalTool tool = SetUp();

        tool.Functions.Select(f => f.Name).ShouldBe(["follow_line", "cut_line", "pause_line"]);
        Parse(tool.PauseLine("L1", 6, 7, "Pause one.")).GetProperty("status").GetString().ShouldBe("accepted");
        Parse(tool.FollowLine("L2", 6, 3400m, "Two.")).GetProperty("status").GetString().ShouldBe("accepted");
        Parse(tool.FollowLine("L2", 9, 3300m, "Three.")).GetProperty("status").GetString().ShouldBe("refused");
        Parse(tool.FollowLine("L3", 6, 100m, "Three.")).GetProperty("status").GetString().ShouldBe("accepted");

        Parse(tool.FollowLine("L3", 9, 200m, "Four.")).GetProperty("reason").GetString().ShouldBe("tooManyCandidates");
    }

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static ProposalTool SetUp()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        HashSet<UserId> members = [Wilma];

        Line Add(string name, LineDirection direction, bool canBeCut) => budget.AddLine(
            new NewLine(home.Id, name, direction, LineType.Fixed, [new Payer(Wilma, 100)], Beneficiary.Household, canBeCut),
            members,
            new HashSet<BeneficiaryTagId>()).Value;

        Line food = Add("Food", LineDirection.Expense, true);
        Line insurance = Add("Insurance", LineDirection.Expense, false);
        Line pets = Add("Pets", LineDirection.Expense, false);
        Line salary = Add("Salary", LineDirection.Income, false);
        budget.Commit(
            1,
            [
                new LineAmount(food.Id, Rand(6000)),
                new LineAmount(insurance.Id, Rand(3500)),
                new LineAmount(pets.Id, Rand(0)),
                new LineAmount(salary.Id, Rand(9000))
            ],
            January);

        ProposalCheck check = new(budget, June, MemberActuals.None, new Dictionary<UserId, string> { [Wilma] = "Wilma" });
        return new ProposalTool(check, new Dictionary<string, LineId> { ["L1"] = food.Id, ["L2"] = insurance.Id, ["L3"] = pets.Id });
    }
}
