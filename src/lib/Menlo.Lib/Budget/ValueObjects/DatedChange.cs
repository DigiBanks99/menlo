using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// A line's baseline amount from a month of its budget's year onwards: the first layer of the plan. A month's baseline
/// is the latest dated change that starts at or before it, so a change stands until a later one replaces it. A line
/// ends with a dated change to R0.
/// </summary>
public sealed class DatedChange
{
    /// <summary>
    /// Private constructor for EF Core hydration, and for the line that makes one.
    /// </summary>
    internal DatedChange(int month, Money amount)
    {
        Month = month;
        Amount = amount;
    }

    /// <summary>
    /// Gets the month, from 1 to 12, the amount starts in.
    /// </summary>
    public int Month { get; }

    /// <summary>
    /// Gets the baseline amount from <see cref="Month"/> onwards.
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
    internal static DatedChange RaisedFrom(int month, InflationRise rise) => new(month, rise.Raised) { Rise = rise };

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
    /// Replaces the amount year copy wrote with another starting point, raised by the same percentage when the line
    /// followed inflation.
    /// </summary>
    internal void StartFrom(Money amount)
    {
        Rise = Rise is { } rise ? InflationRise.Of(amount, rise.Percent) : null;
        Amount = Rise?.Raised ?? amount;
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
}
