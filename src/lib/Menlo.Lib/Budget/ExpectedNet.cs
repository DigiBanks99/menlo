using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Lib.Budget;

/// <summary>
/// What one line, or one category with unsorted payments, does to a month's net.
/// </summary>
/// <param name="Name">The line's name, or the category's.</param>
/// <param name="Amount">What it adds to the net: an overspend is negative.</param>
public sealed record NetEffect(string Name, decimal Amount);

/// <summary>
/// What a month is heading for: its net when every line comes in at its plan, or at what is recorded when that is
/// already larger. Unlike the net in a month's table, it can be judged while the month is open.
/// </summary>
/// <param name="Planned">The net the month plans.</param>
/// <param name="Expected">The net the month is heading for.</param>
/// <param name="Band">How the expected net compares with the planned one. A higher net is better.</param>
/// <param name="Effects">What makes the difference, largest first. The amounts add up to <see cref="Difference"/>.</param>
public sealed record ExpectedNet(decimal Planned, decimal Expected, VarianceBand Band, IReadOnlyList<NetEffect> Effects)
{
    /// <summary>Gets the expected net less the planned one: negative when the month is heading for less than planned.</summary>
    public decimal Difference => Expected - Planned;

    /// <summary>
    /// Works out the household's expected net for a month.
    /// </summary>
    /// <param name="household">The household's view of the stored plan.</param>
    /// <param name="categories">The budget's categories, which name the effects of unsorted payments.</param>
    /// <param name="actuals">What the year's payments add up to for the household.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    public static ExpectedNet ForHousehold(
        BudgetView household,
        IReadOnlyCollection<Category> categories,
        Actuals actuals,
        int month)
    {
        ArgumentNullException.ThrowIfNull(household);
        ArgumentNullException.ThrowIfNull(categories);
        ArgumentNullException.ThrowIfNull(actuals);

        ILookup<CategoryId, LineFigures> lines = household.TableLines
            .Select(line => LineFigures.Of(line, actuals, month))
            .ToLookup(line => line.CategoryId);

        List<NetEffect> effects = [];
        foreach (Category category in categories)
        {
            List<LineFigures> held = [.. lines[category.Id]];
            effects.AddRange(actuals.UnsortedFor(category.Id, month) is { } unsorted
                ? [WithUnsorted(category, held, unsorted, actuals.UnsortedIncomeFor(category.Id, month))]
                : held.Select(line => new NetEffect(line.Name, line.Effect)));
        }

        decimal planned = household.Totals.NetPlanned[month - 1];
        decimal expected = planned + effects.Sum(effect => effect.Amount);

        return new ExpectedNet(
            planned,
            expected,
            VarianceBands.Judge(LineDirection.Income, planned, expected),
            [
                .. effects
                    .Where(effect => effect.Amount != 0m)
                    .OrderByDescending(effect => Math.Abs(effect.Amount))
                    .ThenBy(effect => effect.Name, StringComparer.OrdinalIgnoreCase)
            ]);
    }

    // Unsorted payments are most likely for the category's own lines, so they use up what is still to come on those
    // before they count as more. Which line they are for isn't known, so the category answers for all of its lines.
    private static NetEffect WithUnsorted(Category category, List<LineFigures> lines, decimal unsorted, decimal unsortedIncome)
    {
        decimal spentOver = Over(unsorted - unsortedIncome, LineDirection.Expense);
        decimal receivedOver = Over(unsortedIncome, LineDirection.Income);

        return new NetEffect(category.Name, lines.Sum(line => line.Effect) - spentOver + receivedOver);

        decimal Over(decimal amount, LineDirection direction) =>
            Math.Max(0m, amount - lines.Where(line => line.Direction == direction).Sum(line => line.StillToCome));
    }

    // One line's month: what it plans, what is recorded on it and what it counts as
    private sealed record LineFigures(string Name, CategoryId CategoryId, LineDirection Direction, decimal Planned, decimal Recorded, decimal Counted)
    {
        public decimal StillToCome => Counted - Recorded;

        public decimal Effect => Direction == LineDirection.Income ? Counted - Planned : Planned - Counted;

        public static LineFigures Of(ViewLine line, Actuals actuals, int month)
        {
            decimal planned = line.Planned[month - 1];
            decimal recorded = actuals.ForLine(line.LineId, month) ?? 0m;
            decimal counted = actuals.IsNothingThisMonth(line.LineId, month) ? recorded : Math.Max(planned, recorded);

            return new LineFigures(line.Name, line.CategoryId, line.Direction, planned, recorded, counted);
        }
    }
}
