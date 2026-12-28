namespace Menlo.Lib.Home;

/// <summary>
/// How pressing a household task is, the most pressing first.
/// </summary>
public enum TaskLevel
{
    /// <summary>It has waited too long, or something is wrong.</summary>
    Problem,

    /// <summary>It should be done soon.</summary>
    DoSoon,

    /// <summary>It can wait.</summary>
    WhenYouHaveTime
}

/// <summary>
/// How pressing a task is by its age.
/// </summary>
public static class TaskAge
{
    /// <summary>
    /// The level of a task that belongs to a month: it can wait during its own month, should be done the month after, and
    /// is a problem from the second month after. A month in the future counts as this month.
    /// </summary>
    /// <param name="month">Any day in the task's month.</param>
    /// <param name="today">Today's date, in the household's time zone.</param>
    public static TaskLevel LevelOf(DateOnly month, DateOnly today) => MonthsBetween(month, today) switch
    {
        <= 0 => TaskLevel.WhenYouHaveTime,
        1 => TaskLevel.DoSoon,
        _ => TaskLevel.Problem
    };

    /// <summary>How many months after a day's month another day's month is.</summary>
    /// <param name="from">Any day in the first month.</param>
    /// <param name="to">Any day in the second month.</param>
    public static int MonthsBetween(DateOnly from, DateOnly to) => ((to.Year - from.Year) * 12) + to.Month - from.Month;
}
