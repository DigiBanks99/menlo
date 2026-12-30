using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// What an event line plans in one month. An event line has amounts only in the months chosen for it, so every other
/// month plans R0. The amount is absolute, not a change to a baseline: event lines have no baseline. There is at most
/// one for a month.
/// </summary>
public sealed class EventAmount
{
    /// <summary>
    /// Private constructor for EF Core hydration, and for the line that makes one.
    /// </summary>
    internal EventAmount(int month, Money amount)
    {
        Month = month;
        Amount = amount;
    }

    /// <summary>
    /// Gets the month, from 1 to 12, the amount is planned in.
    /// </summary>
    public int Month { get; }

    /// <summary>
    /// Gets the amount the month plans.
    /// </summary>
    public Money Amount { get; private set; }

    /// <summary>
    /// Gets how year copy raised the amount, when the line followed inflation then and nobody has typed another amount
    /// since; otherwise <see langword="null"/>.
    /// </summary>
    public InflationRise? Rise { get; private set; }

    /// <summary>
    /// Makes an amount year copy raises with inflation.
    /// </summary>
    internal static EventAmount RaisedFrom(int month, InflationRise rise) => new(month, rise.Raised) { Rise = rise };

    /// <summary>
    /// Replaces the amount with a typed one, which takes the place of any rise. The same amount again changes nothing.
    /// </summary>
    internal void Type(Money amount)
    {
        if (amount == Amount)
        {
            return;
        }

        Amount = amount;
        Rise = null;
    }

    /// <summary>
    /// Raises the amount again by another percentage, from the amount before the rise. An amount without a rise stays.
    /// </summary>
    /// <param name="percent">The inflation, or <see langword="null"/> when there is no figure.</param>
    /// <returns>Whether the percentage is another one.</returns>
    internal bool RaiseAgain(decimal? percent)
    {
        if (Rise is not { } rise || rise.Percent == percent)
        {
            return false;
        }

        Rise = InflationRise.Of(rise.From, percent);
        Amount = Rise.Raised;
        return true;
    }

    /// <summary>
    /// Replaces the amount year copy raised with another starting point, raised by the same percentage. An amount without a
    /// rise stays.
    /// </summary>
    internal void StartFrom(Money amount)
    {
        if (Rise is { } rise)
        {
            Rise = InflationRise.Of(amount, rise.Percent);
            Amount = Rise.Raised;
        }
    }
}
