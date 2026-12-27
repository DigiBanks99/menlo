namespace Menlo.Lib.Statements.ValueObjects;

/// <summary>
/// A day and month without a year, as a statement prints a row's date.
/// </summary>
/// <param name="Month">The month, from 1 to 12.</param>
/// <param name="Day">The day of the month, from 1.</param>
public readonly record struct MonthAndDay(int Month, int Day)
{
    /// <summary>
    /// The date in a year, or null when that year has no such day, such as 29 February.
    /// </summary>
    public DateOnly? In(int year) =>
        Month is >= 1 and <= 12 && Day >= 1 && Day <= DateTime.DaysInMonth(year, Month) ? new DateOnly(year, Month, Day) : null;
}
