using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Lib.Budget;

/// <summary>
/// A line in a rental unit's view: the part of it that belongs to the unit, in each month.
/// </summary>
/// <param name="LineId">The line's ID.</param>
/// <param name="Name">The line's name.</param>
/// <param name="CategoryId">The lowest-level category the line is in.</param>
/// <param name="Direction">Whether the line is utility recovery income or an expense the unit shares.</param>
/// <param name="LineType">The line's type, which decides how it is judged.</param>
/// <param name="Planned">What the unit's part of the line plans in each month, January first. Utility recovery counts
/// all of its line; an expense counts the unit's rental share of it.</param>
/// <param name="Actual">The unit's part of the line's actual in each month: what is recorded, or the plan standing in;
/// <see langword="null"/> where an unsorted split turns the stand-in off.</param>
/// <param name="StandIn">Whether each month's actual is the plan standing in, January first.</param>
/// <param name="StoredPlanned">In a preview, what the unit's part of the line plans in the stored plan, when the preview
/// changes it; otherwise <see langword="null"/>.</param>
/// <param name="ProposalId">The proposal a new line is staged in, or <see langword="null"/> for a line of the plan.</param>
public sealed record RentalViewLine(
    LineId LineId,
    string Name,
    CategoryId CategoryId,
    LineDirection Direction,
    LineType LineType,
    IReadOnlyList<decimal> Planned,
    IReadOnlyList<decimal?> Actual,
    IReadOnlyList<bool> StandIn,
    IReadOnlyList<decimal>? StoredPlanned = null,
    ProposalId? ProposalId = null)
{
    /// <summary>
    /// Gets the line as a line of a view, which is what a month's table is laid out from.
    /// </summary>
    public ViewLine ToViewLine() => new(LineId, Name, CategoryId, Direction, LineType, Planned, Actual, StandIn, StoredPlanned, ProposalId);
}

/// <summary>
/// A rental unit's rental profit in one month.
/// </summary>
/// <param name="Month">The month, from 1 to 12.</param>
/// <param name="State">Whether the month is over, still open, or yet to come.</param>
/// <param name="IncomePlanned">The utility recovery planned.</param>
/// <param name="IncomeActual">The utility recovery's actual.</param>
/// <param name="ExpensesPlanned">The unit's rental shares of expenses, planned.</param>
/// <param name="ExpensesActual">The unit's rental shares of expenses, actual.</param>
/// <param name="ProfitPlanned">The utility recovery less the rental shares, planned.</param>
/// <param name="ProfitActual">The utility recovery less the rental shares, actual.</param>
/// <param name="Variance">The actual profit less the planned profit.</param>
/// <param name="Band">The profit's band, with higher than planned better. It is grey until the month is over.</param>
/// <param name="StoredIncomePlanned">In a preview, the utility recovery the stored plan has, when the preview changes it;
/// otherwise <see langword="null"/>.</param>
/// <param name="StoredExpensesPlanned">In a preview, the rental shares the stored plan has, when the preview changes them;
/// otherwise <see langword="null"/>.</param>
/// <param name="StoredProfitPlanned">In a preview, the profit the stored plan has, when the preview changes it;
/// otherwise <see langword="null"/>.</param>
public sealed record RentalViewMonth(
    int Month,
    BudgetMonthState State,
    decimal IncomePlanned,
    decimal IncomeActual,
    decimal ExpensesPlanned,
    decimal ExpensesActual,
    decimal ProfitPlanned,
    decimal ProfitActual,
    decimal Variance,
    VarianceBand Band,
    decimal? StoredIncomePlanned = null,
    decimal? StoredExpensesPlanned = null,
    decimal? StoredProfitPlanned = null);

/// <summary>
/// A rental unit's view of a budget year: per month, its utility recovery income less its rental shares of expenses,
/// planned, actual and judged with the same rules as a net. There is one figure per rental unit.
/// </summary>
/// <param name="RentalUnitId">The rental unit.</param>
/// <param name="Lines">The unit's utility recovery lines, then the expenses it shares, by name.</param>
/// <param name="Months">The rental profit in each month, January first.</param>
public sealed record RentalView(
    RentalUnitId RentalUnitId,
    IReadOnlyList<RentalViewLine> Lines,
    IReadOnlyList<RentalViewMonth> Months)
{
    private const int MonthCount = PlanCalculator.MonthsInYear;
    private const decimal Whole = 100m;

    /// <summary>
    /// Works out a rental unit's view of a year.
    /// </summary>
    /// <param name="year">The budget's calendar year.</param>
    /// <param name="rentalUnitId">The rental unit.</param>
    /// <param name="lines">The budget's lines, with their planned amounts and rental shares.</param>
    /// <param name="actuals">What the year's payments add up to.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <param name="triggerMonths">The month each of the budget's triggers is expected in, from
    /// <see cref="Budget.Entities.Budget.TriggerMonths"/>, so the shares that start with a trigger count from its month.
    /// <see langword="null"/> when the budget has no triggers.</param>
    /// <param name="preview">A preview whose planned amounts, rental shares and new lines stand in for the stored ones, or
    /// <see langword="null"/> for the stored plan. What a preview changes keeps the stored figure beside it.</param>
    public static RentalView Of(
        int year,
        RentalUnitId rentalUnitId,
        IReadOnlyCollection<Line> lines,
        Actuals actuals,
        DateOnly currentMonth,
        IReadOnlyDictionary<TriggerId, int>? triggerMonths = null,
        PlanPreview? preview = null)
    {
        triggerMonths ??= new Dictionary<TriggerId, int>();
        List<(Line? Line, PreviewedLine? Previewed)> candidates =
        [
            .. lines.Select(l => ((Line?)l, preview?.Lines.FirstOrDefault(p => p.Id == l.Id && !p.IsNew))),
            .. (preview?.Lines.Where(l => l.IsNew) ?? []).Select(l => ((Line?)null, (PreviewedLine?)l))
        ];

        List<RentalViewLine> viewLines = [];
        foreach ((Line? line, PreviewedLine? previewed) in candidates
            .OrderBy(c => c.Line?.Direction ?? c.Previewed!.Direction)
            .ThenBy(c => c.Line?.Name ?? c.Previewed!.Name, StringComparer.OrdinalIgnoreCase))
        {
            decimal[] storedShare = line switch
            {
                null => new decimal[MonthCount],
                { Direction: LineDirection.Income } => [.. Enumerable.Repeat(line.RentalUnitId == rentalUnitId ? Whole : 0m, MonthCount)],
                _ => [.. Enumerable.Range(1, MonthCount).Select(m => line.RentalShareFor(rentalUnitId, m, triggerMonths))]
            };
            decimal[] share = previewed is { RentalShares.Count: > 0 }
                ? [.. previewed.RentalShares.Select(month => month.Shares.FirstOrDefault(s => s.RentalUnitId == rentalUnitId)?.Percent ?? 0m)]
                : storedShare;
            if (share.All(s => s == 0m) && storedShare.All(s => s == 0m))
            {
                continue;
            }

            LineId id = line?.Id ?? previewed!.Id;
            CategoryId categoryId = line?.CategoryId ?? previewed!.CategoryId;
            decimal[] stored = line is null ? new decimal[MonthCount] : PlannedMonths(line);
            decimal[] planned = previewed is null ? stored : [.. previewed.Months.Select(m => m.Amount.Amount)];
            decimal[] now = [.. planned.Select((amount, i) => amount * share[i] / Whole)];
            decimal[] was = [.. stored.Select((amount, i) => amount * storedShare[i] / Whole)];
            // A new line has no actual until it is in the plan
            LineActual?[] actual = [.. Enumerable.Range(1, MonthCount).Select(m => line is null ? null : actuals.ActualFor(id, categoryId, m, planned[m - 1]))];
            viewLines.Add(new RentalViewLine(
                id,
                line?.Name ?? previewed!.Name,
                categoryId,
                line?.Direction ?? previewed!.Direction,
                line?.LineType ?? previewed!.LineType,
                now,
                [.. actual.Select((a, i) => a?.Amount * share[i] / Whole)],
                [.. actual.Select(a => a is { IsStandIn: true })],
                now.SequenceEqual(was) ? null : was,
                previewed?.ProposalId));
        }

        List<RentalViewMonth> months = [];
        for (int month = 1; month <= MonthCount; month++)
        {
            int i = month - 1;
            decimal incomePlanned = viewLines.Where(l => l.Direction == LineDirection.Income).Sum(l => l.Planned[i]);
            decimal incomeActual = viewLines.Where(l => l.Direction == LineDirection.Income).Sum(l => l.Actual[i] ?? 0m);
            decimal expensesPlanned = viewLines.Where(l => l.Direction == LineDirection.Expense).Sum(l => l.Planned[i]);
            decimal expensesActual = viewLines.Where(l => l.Direction == LineDirection.Expense).Sum(l => l.Actual[i] ?? 0m);
            decimal profitPlanned = incomePlanned - expensesPlanned;
            decimal storedIncome = viewLines.Where(l => l.Direction == LineDirection.Income).Sum(l => (l.StoredPlanned ?? l.Planned)[i]);
            decimal storedExpenses = viewLines.Where(l => l.Direction == LineDirection.Expense).Sum(l => (l.StoredPlanned ?? l.Planned)[i]);
            decimal profitActual = incomeActual - expensesActual;

            // Like a net, the profit is judged once its month is over, and only if something is recorded in it
            BudgetMonthState state = BudgetCalendar.StateOf(year, month, currentMonth);
            bool anythingRecorded = viewLines.Any(l => actuals.ForLine(l.LineId, month) is not null);
            VarianceBand band = state == BudgetMonthState.Frozen && anythingRecorded
                ? VarianceBands.Judge(LineDirection.Income, profitPlanned, profitActual)
                : VarianceBand.NotKnown;

            months.Add(new RentalViewMonth(
                month,
                state,
                incomePlanned,
                incomeActual,
                expensesPlanned,
                expensesActual,
                profitPlanned,
                profitActual,
                profitActual - profitPlanned,
                band,
                storedIncome == incomePlanned ? null : storedIncome,
                storedExpenses == expensesPlanned ? null : storedExpenses,
                storedIncome - storedExpenses == profitPlanned ? null : storedIncome - storedExpenses));
        }

        return new RentalView(rentalUnitId, viewLines, months);
    }

    private static decimal[] PlannedMonths(Line line)
    {
        decimal[] planned = new decimal[MonthCount];
        foreach (PlannedAmount amount in line.PlannedAmounts)
        {
            planned[amount.Month - 1] = amount.Amount.Amount;
        }

        return planned;
    }
}
