using Menlo.Application.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Statements;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Statements;

/// <summary>
/// A line whose plan stands in for a month, because nothing is recorded on it.
/// </summary>
/// <param name="LineId">The line.</param>
/// <param name="Planned">What it plans for the month, in rand.</param>
public sealed record PlannedNotFoundLine(LineId LineId, decimal Planned);

/// <summary>
/// A month the household's statements cover.
/// </summary>
/// <param name="Month">The month, from 1 to 12.</param>
/// <param name="Lines">The lines with an amount planned and nothing recorded.</param>
public sealed record PlannedNotFoundMonth(int Month, IReadOnlyList<PlannedNotFoundLine> Lines);

/// <summary>
/// Which planned lines have nothing recorded, in the months of a year the household's statements cover.
/// </summary>
/// <param name="Year">The calendar year.</param>
/// <param name="HasStatements">Whether the household has imported a statement.</param>
/// <param name="Months">The covered months, latest first.</param>
/// <param name="LatestMonth">The latest month of the year that is over, or null when none is.</param>
/// <param name="Missing">The accounts that keep that month from being covered.</param>
public sealed record PlannedNotFoundReport(
    int Year,
    bool HasStatements,
    IReadOnlyList<PlannedNotFoundMonth> Months,
    int? LatestMonth,
    IReadOnlyList<UncoveredAccount> Missing);

/// <summary>
/// Works out the "Planned, but not found" report each time it is opened. It only reads: the plan keeps standing in for
/// every line on it, by the same rule as the budget grid (<see cref="Actuals.ActualFor"/>).
/// </summary>
public sealed class PlannedNotFoundHandler(StatementHandlers statements, IBudgetContext budgets, TimeProvider timeProvider)
{
    /// <summary>
    /// Gets a year's report, or null when the year has no budget.
    /// </summary>
    public async Task<PlannedNotFoundReport?> GetAsync(int year, CancellationToken cancellationToken)
    {
        if (await budgets.LoadBudgetAsync(year, cancellationToken) is not { } budget)
        {
            return null;
        }

        IReadOnlyList<StatementSummary> imported = await statements.ListAsync(cancellationToken);
        StatementCoverage coverage = new(
            [.. imported.Select(s => new StatementDays(new UserId(s.MemberId), s.Layout, s.FirstDay, s.LastDay, s.IsFinished))]);
        Actuals actuals = (await budgets.ReadMemberActualsAsync(budget.Id, cancellationToken)).Household;
        int latest = BudgetCalendar.FirstOpenMonth(year, BudgetCalendar.CurrentMonth(timeProvider.GetUtcNow())) - 1;

        return new PlannedNotFoundReport(
            year,
            imported.Count > 0,
            [
                .. Enumerable.Range(1, PlanCalculator.MonthsInYear)
                    .Reverse()
                    .Where(month => coverage.Covers(new DateOnly(year, month, 1)))
                    .Select(month => new PlannedNotFoundMonth(month, NotFound(budget, actuals, month)))
            ],
            latest > 0 ? latest : null,
            latest > 0 ? coverage.Missing(new DateOnly(year, latest, 1)) : []);
    }

    private static List<PlannedNotFoundLine> NotFound(BudgetAggregate budget, Actuals actuals, int month) =>
    [
        .. budget.Lines
            .Where(line => line.TakesPayments)
            .Select(line => (Line: line, Planned: line.PlannedAmounts.FirstOrDefault(amount => amount.Month == month)?.Amount.Amount ?? 0m))
            .Where(line => line.Planned != 0m && actuals.ActualFor(line.Line.Id, line.Line.CategoryId, month, line.Planned) is { IsStandIn: true })
            .Select(line => new PlannedNotFoundLine(line.Line.Id, line.Planned))
    ];
}
