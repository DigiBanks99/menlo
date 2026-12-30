namespace Menlo.Lib.Insights;

/// <summary>
/// What an insight about the household's money is.
/// </summary>
public enum InsightKind
{
    /// <summary>A cost rose by more than inflation since last year.</summary>
    AboveInflation = 1,

    /// <summary>A cost keeps going up.</summary>
    Climbing = 2,

    /// <summary>A fixed cost went to a new amount and stayed there.</summary>
    Jump = 3,

    /// <summary>A cost is high in the same months every year, and the plan doesn't expect it.</summary>
    EveryYearAgain = 4,

    /// <summary>A line costs more than its plan, year after year.</summary>
    PlanIsAlwaysWrong = 5,

    /// <summary>The household keeps paying a merchant that has no line.</summary>
    NoLineForIt = 6,

    /// <summary>All costs together grow faster than all income.</summary>
    CostsOutgrowIncome = 7,

    /// <summary>A cost that can't be cut goes over its plan now and then, in no pattern.</summary>
    CannotBeCutButHurts = 8,

    /// <summary>A line is planned in a few months, but paid in most of them.</summary>
    PlanAndHabitDiffer = 9,

    /// <summary>A member's income is below its plan for months in a row.</summary>
    IncomeBelowPlan = 10,

    /// <summary>A line is on plan or better.</summary>
    GoingWell = 11
}
