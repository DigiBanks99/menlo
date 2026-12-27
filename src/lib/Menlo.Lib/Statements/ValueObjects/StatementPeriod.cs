using CSharpFunctionalExtensions;
using Menlo.Lib.Statements.Errors;

namespace Menlo.Lib.Statements.ValueObjects;

/// <summary>
/// The first and last day a statement covers. A statement prints its rows' dates without a year, so the period is what
/// says which year each one falls in.
/// </summary>
public sealed record StatementPeriod
{
    /// <summary>The most days a statement can cover. Over a year, a day and month could mean two dates.</summary>
    public const int MaxDays = 366;

    private StatementPeriod(DateOnly firstDay, DateOnly lastDay)
    {
        FirstDay = firstDay;
        LastDay = lastDay;
    }

    /// <summary>Gets the first day the statement covers.</summary>
    public DateOnly FirstDay { get; }

    /// <summary>Gets the last day the statement covers.</summary>
    public DateOnly LastDay { get; }

    /// <summary>
    /// Creates a period.
    /// </summary>
    /// <returns>The period, or why it isn't one.</returns>
    public static Result<StatementPeriod, StatementError> Create(DateOnly firstDay, DateOnly lastDay)
    {
        if (lastDay < firstDay)
        {
            return new StatementPeriodBackwardsError();
        }

        if (lastDay.DayNumber - firstDay.DayNumber >= MaxDays)
        {
            return new StatementPeriodTooLongError();
        }

        return new StatementPeriod(firstDay, lastDay);
    }

    /// <summary>
    /// The date a day and month mean on this statement: the one inside the period or, for a purchase made before the
    /// period began and only charged in it, the one nearest to it.
    /// </summary>
    /// <returns>The date, or null when no year near the period has that day.</returns>
    public DateOnly? DateOf(MonthAndDay day)
    {
        DateOnly? nearest = null;
        for (int year = Math.Max(FirstDay.Year - 1, DateOnly.MinValue.Year); year <= Math.Min(LastDay.Year + 1, DateOnly.MaxValue.Year); year++)
        {
            if (day.In(year) is { } date && (nearest is null || DaysOutside(date) < DaysOutside(nearest.Value)))
            {
                nearest = date;
            }
        }

        return nearest;
    }

    private int DaysOutside(DateOnly date) =>
        Math.Max(0, Math.Max(FirstDay.DayNumber - date.DayNumber, date.DayNumber - LastDay.DayNumber));
}
