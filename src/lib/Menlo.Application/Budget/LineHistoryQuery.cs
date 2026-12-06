using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Application.Budget;

/// <summary>
/// The query that follows a line back across years through the line it was copied from.
/// </summary>
public static class LineHistoryQuery
{
    /// <summary>
    /// Reads a line's history: the line itself, then the line each year's copy came from, back until a line has no
    /// earlier line. Each year carries the line's planned amounts and the actuals recorded on it, not the plan standing
    /// in.
    /// </summary>
    /// <param name="context">The budget slice of the database.</param>
    /// <param name="lineId">The line to start from.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    /// <returns>The line's history, or <see langword="null"/> when no budget has the line.</returns>
    public static async Task<LineHistory?> ReadLineHistoryAsync(
        this IBudgetContext context,
        LineId lineId,
        CancellationToken cancellationToken)
    {
        List<LineYear> years = [];
        HashSet<LineId> seen = [];
        LineId? next = lineId;
        while (next is { } id && seen.Add(id))
        {
            BudgetAggregate? budget = await context.Budgets
                .AsNoTracking()
                .Where(b => b.Lines.Any(l => l.Id == id))
                .SingleOrDefaultAsync(cancellationToken);

            // A line that is gone ends the chain
            if (budget is null)
            {
                break;
            }

            Line line = budget.Lines.Single(l => l.Id == id);
            Actuals actuals = await context.ReadActualsAsync(budget.Id, cancellationToken);
            years.Add(LineYear.Of(budget.Year, line, actuals));
            next = line.CopiedFromLineId;
        }

        return years.Count == 0 ? null : new LineHistory(years);
    }
}
