using System.Text.Json.Serialization;
using Menlo.Lib.Budget.Entities;

namespace Menlo.Lib.Budget;

/// <summary>
/// How an actual compares with its plan, which sets the colour it is shown in.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum VarianceBand
{
    /// <summary>Grey: nothing is known yet, or the month is still open.</summary>
    NotKnown = 0,

    /// <summary>Green: within the on-plan band.</summary>
    OnPlan = 1,

    /// <summary>Blue: beyond the on-plan band the right way, under on an expense or over on income.</summary>
    Better = 2,

    /// <summary>Amber: beyond the on-plan band the wrong way.</summary>
    Worse = 3,

    /// <summary>Red: more than 20% and at least R500 the wrong way.</summary>
    WellWorse = 4
}

/// <summary>
/// The rules that put an actual in a <see cref="VarianceBand"/>. They are the same for every line type and for income
/// and expenses, with the direction flipped. The numbers are set here and nowhere else.
/// </summary>
public static class VarianceBands
{
    /// <summary>The share of the plan an actual can be off and still be on plan.</summary>
    public const decimal OnPlanShare = 0.05m;

    /// <summary>The amount in rand an actual can be off and still be on plan, when it is larger than the share.</summary>
    public const decimal OnPlanAmount = 50m;

    /// <summary>The share of the plan an actual must be worse by to be well worse.</summary>
    public const decimal WellWorseShare = 0.20m;

    /// <summary>The amount in rand an actual must be worse by, at least, to be well worse.</summary>
    public const decimal WellWorseAmount = 500m;

    /// <summary>
    /// Puts a recorded actual in a band against its plan.
    /// </summary>
    /// <param name="direction">Whether the line is income or an expense.</param>
    /// <param name="planned">What was planned.</param>
    /// <param name="actual">What was recorded.</param>
    public static VarianceBand Judge(LineDirection direction, decimal planned, decimal actual)
    {
        decimal difference = actual - planned;
        if (Math.Abs(difference) <= Math.Max(Math.Abs(planned) * OnPlanShare, OnPlanAmount))
        {
            return VarianceBand.OnPlan;
        }

        decimal worseBy = direction == LineDirection.Expense ? difference : -difference;
        if (worseBy < 0)
        {
            return VarianceBand.Better;
        }

        // Against a plan of R0 any amount is more than 20% of it
        bool overShare = worseBy > Math.Abs(planned) * WellWorseShare;
        return overShare && worseBy >= WellWorseAmount ? VarianceBand.WellWorse : VarianceBand.Worse;
    }

    /// <summary>
    /// Puts a recorded actual in the current month in a band. The month is still open, so only what is certain
    /// shows: an expense already over its plan is worse, and income that has met its plan is on plan. Anything else
    /// is not known yet.
    /// </summary>
    /// <param name="direction">Whether the line is income or an expense.</param>
    /// <param name="planned">What was planned.</param>
    /// <param name="actual">What has been recorded so far this month.</param>
    public static VarianceBand JudgeCurrentMonth(LineDirection direction, decimal planned, decimal actual)
    {
        VarianceBand band = Judge(direction, planned, actual);
        return direction switch
        {
            LineDirection.Expense when band is VarianceBand.Worse or VarianceBand.WellWorse => band,
            LineDirection.Income when actual >= planned => VarianceBand.OnPlan,
            _ => VarianceBand.NotKnown
        };
    }
}
