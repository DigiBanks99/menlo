using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// A rise or fall in a line's baseline from a month onwards, as a percentage or an amount, for example "+10% from
/// June". Within one budget it applies on top of the line's dated changes, from its month to December. It keeps its
/// rate, so year copy can plan it again in next year at the same rate. It has either a percentage or an amount, never
/// both.
/// </summary>
public sealed class YearlyChange
{
    /// <summary>
    /// Private constructor for EF Core hydration, and for the line that makes one.
    /// </summary>
    internal YearlyChange(YearlyChangeId id, int fromMonth, decimal? percent, Money? amount)
    {
        Id = id;
        FromMonth = fromMonth;
        Percent = percent;
        Amount = amount;
    }

    /// <summary>
    /// Gets the unique identifier for this yearly change.
    /// </summary>
    public YearlyChangeId Id { get; }

    /// <summary>
    /// Gets the month, from 1 to 12, the change starts in.
    /// </summary>
    public int FromMonth { get; }

    /// <summary>
    /// Gets the percentage the baseline rises by (or falls by, when negative), or <see langword="null"/> when the change
    /// is an amount.
    /// </summary>
    public decimal? Percent { get; }

    /// <summary>
    /// Gets the amount the baseline rises by (or falls by, when negative), or <see langword="null"/> when the change is
    /// a percentage.
    /// </summary>
    public Money? Amount { get; }

    /// <summary>
    /// Applies the change to a baseline. A line never plans below R0.
    /// </summary>
    /// <param name="baseline">The amount before this change.</param>
    public Money Apply(Money baseline)
    {
        Money changed = Percent is { } percent
            ? baseline.Multiply(1 + (percent / 100m))
            : baseline.Add(Amount ?? Money.Zero(baseline.Currency)).Value;

        return changed.Amount < 0 ? Money.Zero(baseline.Currency) : changed;
    }

    /// <summary>
    /// Makes the same change, under a new ID, for next year's copy of the line.
    /// </summary>
    internal YearlyChange CopyToNextYear() => new(YearlyChangeId.NewId(), FromMonth, Percent, Amount);
}
