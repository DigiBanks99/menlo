using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// A rise or fall in a line's amount in chosen months only, as a percentage or an amount, for example "+25% in June,
/// July and August". It sits on the baseline, yearly changes and conditional changes, under any override. It is
/// relative: in the other months the line plans what it would without it, so a later change to the baseline moves
/// the months the variation shapes too. It keeps its months and its rate, so year copy can carry it into next year.
/// It has either a percentage or an amount, never both. It never reaches back: a month that was frozen when it was
/// added keeps what it planned, and doesn't count as shaped by it.
/// </summary>
public sealed class SeasonalVariation
{
    private readonly int[] _months;

    /// <summary>
    /// Private constructor for EF Core hydration, and for the line that makes one.
    /// </summary>
    internal SeasonalVariation(SeasonalVariationId id, IReadOnlyList<int> months, int appliesFromMonth, decimal? percent, Money? amount)
    {
        Id = id;
        _months = [.. months.Distinct().Order()];
        AppliesFromMonth = appliesFromMonth;
        Percent = percent;
        Amount = amount;
    }

    /// <summary>
    /// Gets the unique identifier for this seasonal variation.
    /// </summary>
    public SeasonalVariationId Id { get; }

    /// <summary>
    /// Gets the months, each from 1 to 12, the variation shapes, earliest first.
    /// </summary>
    public IReadOnlyList<int> Months => _months;

    /// <summary>
    /// Gets the first month, from 1 to 12, the variation can shape: the current month when it was added, or January
    /// for a copy in next year. A chosen month before it was frozen then and was left alone.
    /// </summary>
    public int AppliesFromMonth { get; }

    /// <summary>
    /// Gets the percentage the amount rises by (or falls by, when negative), or <see langword="null"/> when the
    /// variation is an amount.
    /// </summary>
    public decimal? Percent { get; }

    /// <summary>
    /// Gets the amount the line rises by (or falls by, when negative), or <see langword="null"/> when the variation is
    /// a percentage.
    /// </summary>
    public Money? Amount { get; }

    /// <summary>
    /// Whether the variation shapes a month: it is one of its months, and not one that was frozen when it was added.
    /// </summary>
    /// <param name="month">The month, from 1 to 12.</param>
    public bool AppliesIn(int month) => month >= AppliesFromMonth && Array.IndexOf(_months, month) >= 0;

    /// <summary>
    /// Applies the variation to an amount. A line never plans below R0.
    /// </summary>
    /// <param name="before">The amount before this variation.</param>
    public Money Apply(Money before)
    {
        Money changed = Percent is { } percent
            ? before.Multiply(1 + (percent / 100m))
            : before.Add(Amount ?? Money.Zero(before.Currency)).Value;

        return changed.Amount < 0 ? Money.Zero(before.Currency) : changed;
    }

    /// <summary>
    /// Makes the same variation, under a new ID, for next year's copy of the line.
    /// </summary>
    internal SeasonalVariation CopyToNextYear() => new(SeasonalVariationId.NewId(), _months, appliesFromMonth: 1, Percent, Amount);
}
