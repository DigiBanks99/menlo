using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// A rise or fall in a line's amount from a trigger's month onwards, as a percentage or an amount, for example "+10%
/// once the new school starts". It sits on the baseline, under any override, and follows its trigger: when the trigger
/// moves, so does the month it starts in. It has either a percentage or an amount, never both.
/// </summary>
public sealed class ConditionalChange
{
    /// <summary>
    /// Private constructor for EF Core hydration, and for the line that makes one.
    /// </summary>
    internal ConditionalChange(ConditionalChangeId id, TriggerId triggerId, decimal? percent, Money? amount)
    {
        Id = id;
        TriggerId = triggerId;
        Percent = percent;
        Amount = amount;
    }

    /// <summary>
    /// Gets the unique identifier for this conditional change.
    /// </summary>
    public ConditionalChangeId Id { get; }

    /// <summary>
    /// Gets the trigger whose month the change starts in.
    /// </summary>
    public TriggerId TriggerId { get; }

    /// <summary>
    /// Gets the percentage the amount rises by (or falls by, when negative), or <see langword="null"/> when the change
    /// is an amount.
    /// </summary>
    public decimal? Percent { get; }

    /// <summary>
    /// Gets the amount the line rises by (or falls by, when negative), or <see langword="null"/> when the change is a
    /// percentage.
    /// </summary>
    public Money? Amount { get; }

    /// <summary>
    /// Applies the change to an amount. A line never plans below R0.
    /// </summary>
    /// <param name="before">The amount before this change.</param>
    public Money Apply(Money before)
    {
        Money changed = Percent is { } percent
            ? before.Multiply(1 + (percent / 100m))
            : before.Add(Amount ?? Money.Zero(before.Currency)).Value;

        return changed.Amount < 0 ? Money.Zero(before.Currency) : changed;
    }

    /// <summary>
    /// Makes the same change, under a new ID, following a trigger of next year's budget.
    /// </summary>
    /// <param name="triggerId">Next year's copy of the trigger.</param>
    internal ConditionalChange CopyToNextYear(TriggerId triggerId) => new(ConditionalChangeId.NewId(), triggerId, Percent, Amount);
}
