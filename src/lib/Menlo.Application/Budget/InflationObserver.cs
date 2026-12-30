using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.Enums;
using Menlo.Lib.GlobalVariables.ValueObjects;
using System.Globalization;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Application.Budget;

/// <summary>
/// Plans the lines that followed inflation at year copy again, when the inflation that counts on 1 January of the current
/// year or the next one changes. A year before that is over, so its budget stays as it is.
/// </summary>
/// <param name="context">Where the budgets are.</param>
/// <param name="time">The clock, which says what month it is.</param>
internal sealed class InflationObserver(IBudgetContext context, TimeProvider time) : IGlobalVariableObserver
{
    // As the pages write an amount: the spaces don't break a line
    private static readonly NumberFormatInfo Rand = new() { NumberGroupSeparator = "\u00a0", NumberDecimalSeparator = "." };

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> BeforeSavingAsync(GlobalVariableChange change, CancellationToken cancellationToken)
    {
        if (change.Kind != GlobalVariableKind.InflationRate)
        {
            return [];
        }

        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        List<string> messages = [];
        AppliedInflation? yearBefore = null;
        foreach (int year in new[] { currentMonth.Year, currentMonth.Year + 1 })
        {
            DateOnly january = new(year, 1, 1);
            decimal? percent = change.After<InflationRate>(january)?.Value.Percent;
            bool sameFigure = change.Before<InflationRate>(january)?.Value.Percent == percent;

            // Next year also starts from this year's December, so a correction to this year alone still reaches it
            if ((sameFigure && yearBefore is null)
                || await context.LoadBudgetAsync(year, cancellationToken) is not { } budget)
            {
                continue;
            }

            yearBefore = budget.ApplyInflation(percent, currentMonth, yearBefore);
            if (yearBefore.LinesChanged > 0)
            {
                messages.Add(Sentence(yearBefore));
            }
        }

        return messages;
    }

    // Such as "12 lines in the 2028 budget changed, R 340 less for the year."
    private static string Sentence(AppliedInflation applied)
    {
        decimal difference = applied.Difference.Amount;
        decimal size = Math.Abs(difference);
        string amount = size.ToString(size == decimal.Truncate(size) ? "N0" : "N2", Rand);
        string effect = difference == 0m ? "with the same total for the year" : $"R\u00a0{amount} {(difference < 0m ? "less" : "more")} for the year";
        string lines = applied.LinesChanged == 1 ? "1 line" : $"{applied.LinesChanged.ToString(CultureInfo.InvariantCulture)} lines";

        return string.Create(CultureInfo.InvariantCulture, $"{lines} in the {applied.Year} budget changed, {effect}.");
    }
}
