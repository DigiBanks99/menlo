using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget;

/// <summary>
/// The personal, household and rental views follow triggered who-pays changes and rental shares month by month, with
/// the current month pinned to May.
/// </summary>
public sealed class TriggerEffectViewTests
{
    private static readonly UserId Anna = UserId.NewId();
    private static readonly UserId Ben = UserId.NewId();
    private static readonly RentalUnitId Flat = RentalUnitId.NewId();
    private static readonly DateOnly May2027 = new(2027, 5, 1);
    private static readonly HashSet<UserId> Members = [Anna, Ben];
    private static readonly IReadOnlySet<RentalUnitId> Units = new HashSet<RentalUnitId> { Flat };

    [Test]
    public void AMembersTotalsFollowATriggeredSplitFromItsMonthAndWhenTheTriggerMoves()
    {
        (BudgetAggregate budget, Line help, Trigger trigger) = NewBudget();
        budget.AddTriggeredPayers(help.Id, trigger.Id, [new Payer(Anna, 30), new Payer(Ben, 70)], May2027, Members);

        decimal[] Anna1() => [.. BudgetView.Personal(budget, Anna, MemberActuals.None).Totals.ExpensesPlanned];
        decimal[] Ben1() => [.. BudgetView.Personal(budget, Ben, MemberActuals.None).Totals.ExpensesPlanned];

        // Anna pays all of R1000 until June, then 30%
        Anna1().Skip(4).ShouldBe([1_000m, 300m, 300m, 300m, 300m, 300m, 300m, 300m]);
        Ben1().Skip(4).ShouldBe([0m, 700m, 700m, 700m, 700m, 700m, 700m, 700m]);

        budget.UpdateTrigger(trigger.Id, null, 8, May2027);

        Anna1().Skip(4).ShouldBe([1_000m, 1_000m, 1_000m, 300m, 300m, 300m, 300m, 300m]);
        Ben1().Skip(4).ShouldBe([0m, 0m, 0m, 700m, 700m, 700m, 700m, 700m]);

        BudgetView household = BudgetView.Household(
        [
            BudgetView.Personal(budget, Anna, MemberActuals.None),
            BudgetView.Personal(budget, Ben, MemberActuals.None)
        ]);
        household.Totals.ExpensesPlanned.ShouldAllBe(amount => amount == 1_000m || amount == 0m);
        household.Totals.ExpensesPlanned.Skip(4).ShouldAllBe(amount => amount == 1_000m);
    }

    [Test]
    public void ARentalUnitsViewFollowsATriggeredShare()
    {
        (BudgetAggregate budget, Line help, Trigger trigger) = NewBudget();
        budget.AddTriggeredRentalShare(help.Id, trigger.Id, Flat, 25m, May2027, Units);

        RentalView before = RentalView.Of(2027, Flat, budget.Lines, Actuals.None, May2027, budget.TriggerMonths);

        before.Months[4].ExpensesPlanned.ShouldBe(0m);
        before.Months[5].ExpensesPlanned.ShouldBe(250m);

        budget.UpdateTrigger(trigger.Id, null, 8, May2027);

        RentalView moved = RentalView.Of(2027, Flat, budget.Lines, Actuals.None, May2027, budget.TriggerMonths);

        moved.Months[5].ExpensesPlanned.ShouldBe(0m);
        moved.Months[6].ExpensesPlanned.ShouldBe(0m);
        moved.Months[7].ExpensesPlanned.ShouldBe(250m);
    }

    [Test]
    public void AMonthBeforeTheCurrentOneKeepsItsFiguresWhenTheTriggerMoves()
    {
        (BudgetAggregate budget, Line help, Trigger trigger) = NewBudget();
        budget.AddTriggeredPayers(help.Id, trigger.Id, [new Payer(Anna, 30), new Payer(Ben, 70)], May2027, Members);
        budget.AddTriggeredRentalShare(help.Id, trigger.Id, Flat, 25m, May2027, Units);
        DateOnly august = new(2027, 8, 1);

        budget.UpdateTrigger(trigger.Id, null, 10, august);

        decimal[] anna = [.. BudgetView.Personal(budget, Anna, MemberActuals.None).Totals.ExpensesPlanned];
        RentalView flat = RentalView.Of(2027, Flat, budget.Lines, Actuals.None, august, budget.TriggerMonths);

        // June and July, which are over, keep the split and the share; August and September are back to the old ways
        anna.Skip(4).Take(6).ShouldBe([1_000m, 300m, 300m, 1_000m, 1_000m, 300m]);
        flat.Months.Skip(4).Take(6).Select(m => m.ExpensesPlanned).ShouldBe([0m, 250m, 250m, 0m, 0m, 250m]);
    }

    private static (BudgetAggregate Budget, Line Line, Trigger Trigger) NewBudget()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        Line help = budget.AddLine(
            new NewLine(home.Id, "House help", LineDirection.Expense, LineType.Fixed, [new Payer(Anna, 100)], Beneficiary.Household),
            Members,
            new HashSet<BeneficiaryTagId>(),
            Units).Value;
        budget.Commit(5, [new LineAmount(help.Id, Money.Create(1_000m, "ZAR").Value)], May2027);
        Trigger june = budget.AddTrigger("Helper starts", 6, May2027).Value;
        return (budget, help, june);
    }
}
