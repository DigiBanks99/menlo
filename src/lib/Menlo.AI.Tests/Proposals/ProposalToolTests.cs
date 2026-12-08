using Menlo.AI.Analysis;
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
    private static readonly UserId Pieter = UserId.NewId();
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
    public void AFollowPlansWhatTheLineIsBeingPaidAndTheModelHasNoAmountToGive()
    {
        ProposalTool tool = SetUp();

        JsonElement answer = Parse(tool.FollowLine("L2", 6, "Insurance is paid."));

        answer.GetProperty("status").GetString().ShouldBe("accepted");
        answer.GetProperty("line").GetProperty("plannedAfter").GetDecimal().ShouldBe(3400m);
        tool.Functions.Single(f => f.Name == "follow_line").JsonSchema.GetProperty("properties").TryGetProperty("amount", out _).ShouldBeFalse();
    }

    [Test]
    public void ARefusalTellsTheAgentWhyAndALineItWasNotOfferedIsRefused()
    {
        ProposalTool tool = SetUp();

        JsonElement notCuttable = Parse(tool.CutLine("L2", 6, 3000m, "Insurance."));
        JsonElement unknown = Parse(tool.FollowLine("L9", 6, "Nothing."));

        notCuttable.GetProperty("status").GetString().ShouldBe("refused");
        notCuttable.GetProperty("reason").GetString().ShouldBe("notMarkedCanBeCut");
        notCuttable.GetProperty("message").GetString()!.ShouldContain("Insurance");
        unknown.GetProperty("reason").GetString().ShouldBe("unknownLine");
    }

    [Test]
    public void TheToolOffersItsFunctionsAndAFourthSuggestionIsRefused()
    {
        ProposalTool tool = SetUp();

        tool.Functions.Select(f => f.Name).ShouldBe(["follow_line", "cut_line", "pause_line", "change_payers", "move_money"]);
        Parse(tool.PauseLine("L1", 6, 7, "Pause one.")).GetProperty("status").GetString().ShouldBe("accepted");
        Parse(tool.FollowLine("L2", 6, "Two.")).GetProperty("status").GetString().ShouldBe("accepted");
        Parse(tool.FollowLine("L2", 9, "Three.")).GetProperty("status").GetString().ShouldBe("refused");
        Parse(tool.FollowLine("L3", 6, "Three.")).GetProperty("status").GetString().ShouldBe("accepted");

        Parse(tool.FollowLine("L3", 9, "Four.")).GetProperty("reason").GetString().ShouldBe("tooManyCandidates");
    }

    [Test]
    public void AWhoPaysCandidateIsRefusedUntilThePayersWereLookedUpInThisRun()
    {
        (ProposalTool tool, PayersTool payers) = SetUpWithPayers();
        PayerShare[] split = [new("Wilma", 50), new("Pieter", 50)];

        JsonElement before = Parse(tool.ChangePayers("L1", 6, split, "Share."));
        JsonElement moveBefore = Parse(tool.MoveMoney("L1", 6, "Wilma", "Pieter", 20, "Move."));
        payers.LinePayers("L1");
        JsonElement after = Parse(tool.ChangePayers("L1", 6, split, "Share."));

        before.GetProperty("reason").GetString().ShouldBe("payersNotLookedUp");
        moveBefore.GetProperty("reason").GetString().ShouldBe("payersNotLookedUp");
        after.GetProperty("status").GetString().ShouldBe("accepted");
        after.GetProperty("kind").GetString().ShouldBe("whoPays");
        after.GetProperty("payersAfter").EnumerateArray().Select(p => p.GetProperty("percent").GetInt32()).ShouldBe([50, 50]);
        after.GetProperty("nets").EnumerateArray().Single(n => n.GetProperty("net").GetString() == "Pieter")
            .GetProperty("planned")[5].GetDecimal().ShouldBe(-3000m);
    }

    [Test]
    public void ALookupOfOneLineDoesNotOpenAnother()
    {
        (ProposalTool tool, PayersTool payers) = SetUpWithPayers();
        payers.LinePayers("L2");

        JsonElement answer = Parse(tool.ChangePayers("L1", 6, [new("Wilma", 50), new("Pieter", 50)], "Share."));

        answer.GetProperty("reason").GetString().ShouldBe("payersNotLookedUp");
    }

    [Test]
    public void AWhoPaysCandidateNamesOnlyMembersAndTheSharesMustAddUpToOneHundred()
    {
        (ProposalTool tool, PayersTool payers) = SetUpWithPayers();
        payers.LinePayers("L1");

        JsonElement stranger = Parse(tool.ChangePayers("L1", 6, [new("Wilma", 50), new("Nobody", 50)], "Share."));
        JsonElement short100 = Parse(tool.ChangePayers("L1", 6, [new("Wilma", 50), new("Pieter", 40)], "Share."));
        JsonElement unknownLine = Parse(tool.MoveMoney("L9", 6, "Wilma", "Pieter", 10, "Move."));

        stranger.GetProperty("reason").GetString().ShouldBe("unknownMember");
        short100.GetProperty("reason").GetString().ShouldBe("invalidPayers");
        unknownLine.GetProperty("reason").GetString().ShouldBe("unknownLine");
    }

    [Test]
    public void MovingMoneyIsAnsweredWithTheNewSplitAndNets()
    {
        (ProposalTool tool, PayersTool payers) = SetUpWithPayers();
        payers.LinePayers("L1");

        JsonElement answer = Parse(tool.MoveMoney("L1", 6, "wilma", "Pieter", 30, "Pieter takes some."));

        tool.Functions.Select(f => f.Name).ShouldContain("move_money");
        tool.Functions.Select(f => f.Name).ShouldContain("change_payers");
        answer.GetProperty("status").GetString().ShouldBe("accepted");
        answer.GetProperty("kind").GetString().ShouldBe("moveMoney");
        answer.GetProperty("payersBefore").EnumerateArray().Select(p => p.GetProperty("percent").GetInt32()).ShouldBe([100]);
        answer.GetProperty("payersAfter").EnumerateArray().Select(p => (p.GetProperty("member").GetString(), p.GetProperty("percent").GetInt32()))
            .ShouldBe([("Wilma", 70), ("Pieter", 30)]);
    }

    private static (ProposalTool Tool, PayersTool Payers) SetUpWithPayers()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        HashSet<UserId> members = [Wilma, Pieter];
        Line Add(string name, LineDirection direction) => budget.AddLine(
            new NewLine(home.Id, name, direction, LineType.Fixed, [new Payer(Wilma, 100)], Beneficiary.Household, true),
            members,
            new HashSet<BeneficiaryTagId>()).Value;

        Line food = Add("Food", LineDirection.Expense);
        Line pets = Add("Pets", LineDirection.Expense);
        Line salary = Add("Salary", LineDirection.Income);
        budget.Commit(1, [new LineAmount(food.Id, Rand(6000)), new LineAmount(pets.Id, Rand(100)), new LineAmount(salary.Id, Rand(9000))], January);

        Dictionary<UserId, string> names = new() { [Wilma] = "Wilma", [Pieter] = "Pieter" };
        Dictionary<string, LineId> keys = new() { ["L1"] = food.Id, ["L2"] = pets.Id };
        PayerLookups lookups = new();
        ProposalCheck check = new(budget, June, MemberActuals.None, names);
        return (new ProposalTool(check, keys, lookups), new PayersTool(budget, June, keys, names, lookups));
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

        MemberActuals actuals = MemberActuals.From(
        [
            new MemberSplit(Wilma, new ActualSplit(PaymentKind.ExpensePayment, 5, insurance.Id, null, 3400m)),
            new MemberSplit(Wilma, new ActualSplit(PaymentKind.ExpensePayment, 5, pets.Id, null, 100m))
        ]);
        ProposalCheck check = new(budget, June, actuals, new Dictionary<UserId, string> { [Wilma] = "Wilma" });
        return new ProposalTool(check, new Dictionary<string, LineId> { ["L1"] = food.Id, ["L2"] = insurance.Id, ["L3"] = pets.Id });
    }
}
