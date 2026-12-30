using Menlo.Application.Auth;
using Menlo.Application.Budget;
using Menlo.Application.Statements;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Insights;
using Menlo.Lib.Statements;
using Menlo.Lib.Statements.Enums;
using Microsoft.EntityFrameworkCore;

namespace Menlo.Application.Insights;

/// <summary>
/// Reads the household's history: every budget year with what was recorded in it, and the months its statements cover.
/// </summary>
/// <param name="budgets">The budget slice of the database.</param>
/// <param name="statements">The statements slice of the database.</param>
/// <param name="users">The members, by name.</param>
/// <param name="timeProvider">Says what the current month is.</param>
public sealed class HouseholdHistoryQuery(IBudgetContext budgets, IStatementContext statements, IUserContext users, TimeProvider timeProvider)
{
    /// <summary>
    /// Reads every year. It takes a few queries, however many years there are.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    public async Task<HouseholdHistory> ReadAsync(CancellationToken cancellationToken)
    {
        // A payslip's other lines show how its net pay is made up, so only net pay counts, and it isn't on the payslip
        var years = await budgets.Budgets
            .AsNoTracking()
            .OrderBy(budget => budget.Year)
            .Select(budget => new
            {
                budget.Id,
                budget.Year,
                Categories = budget.Categories.Select(category => new { category.Id, category.Name }).ToList(),
                Lines = budget.Lines
                    .Where(line => line.PayslipId == null)
                    .Select(line => new
                    {
                        line.Id,
                        line.Name,
                        line.CategoryId,
                        line.Direction,
                        line.LineType,
                        line.CopiedFromLineId,
                        IsSeasonal = line.SeasonalVariations.Any(),
                        Planned = line.PlannedAmounts.Select(planned => new { planned.Month, planned.Amount }).ToList(),
                        YearlyChanges = line.YearlyChanges.Select(change => new { change.FromMonth, change.Percent, change.Amount }).ToList(),
                        ConditionalChanges = line.ConditionalChanges.Select(change => new { change.TriggerId, change.Percent, change.Amount }).ToList()
                    })
                    .ToList(),
                Triggers = budget.Triggers
                    .Where(trigger => trigger.State == TriggerState.Realized)
                    .Select(trigger => new { trigger.Id, trigger.Name, trigger.ExpectedMonth })
                    .ToList()
            })
            .AsSplitQuery()
            .ToListAsync(cancellationToken);

        ILookup<BudgetId, MemberSplit> splits = await ReadSplitsAsync(cancellationToken);

        return new HouseholdHistory(
            BudgetCalendar.CurrentMonth(timeProvider.GetUtcNow()),
            [
                .. years.Select(year => new HistoryYear(
                    year.Year,
                    [.. year.Categories.Select(category => new HistoryCategory(category.Id, category.Name))],
                    [
                        .. year.Lines.Select(line => new HistoryLine(
                            line.Id,
                            line.Name,
                            line.CategoryId,
                            line.Direction,
                            line.LineType,
                            Months(line.Planned.Select(planned => (planned.Month, planned.Amount.Amount))))
                        {
                            CopiedFrom = line.CopiedFromLineId,
                            IsSeasonal = line.IsSeasonal,
                            KnownRises =
                            [
                                .. line.YearlyChanges
                                    .Select(change => new KnownRise(change.FromMonth, change.Percent, change.Amount?.Amount))
                                    .Concat(line.ConditionalChanges.Join(
                                        year.Triggers,
                                        change => change.TriggerId,
                                        trigger => trigger.Id,
                                        (change, trigger) => new KnownRise(trigger.ExpectedMonth, change.Percent, change.Amount?.Amount, trigger.Name)))
                                    .Where(rise => (rise.Percent ?? rise.Amount) > 0m)
                            ]
                        })
                    ],
                    MemberActuals.From(splits[year.Id])))
            ],
            await ReadCoverageAsync(cancellationToken))
        {
            Members = await users.Users.AsNoTracking().ToDictionaryAsync(user => user.Id, user => user.DisplayName, cancellationToken)
        };
    }

    private async Task<ILookup<BudgetId, MemberSplit>> ReadSplitsAsync(CancellationToken cancellationToken)
    {
        var rows = await budgets.Payments
            .AsNoTracking()
            .SelectMany(payment => payment.Splits, (payment, split) => new
            {
                payment.BudgetId,
                payment.MemberId,
                payment.Kind,
                payment.Date,
                split.LineId,
                split.CategoryId,
                split.Amount
            })
            .ToListAsync(cancellationToken);

        return rows.ToLookup(
            row => row.BudgetId,
            row => new MemberSplit(row.MemberId, new ActualSplit(row.Kind, row.Date.Month, row.LineId, row.CategoryId, row.Amount.Amount)));
    }

    private async Task<StatementCoverage> ReadCoverageAsync(CancellationToken cancellationToken) => new(
        await statements.Statements
            .AsNoTracking()
            .OrderBy(statement => statement.UploadedAt)
            .Select(statement => new StatementDays(
                statement.MemberId,
                statement.Layout,
                statement.FirstDay,
                statement.LastDay,
                !statement.Rows.Any(row => row.Decision == StatementRowDecision.Undecided)))
            .ToListAsync(cancellationToken));

    private static decimal[] Months(IEnumerable<(int Month, decimal Amount)> planned)
    {
        decimal[] months = new decimal[PlanCalculator.MonthsInYear];
        foreach ((int month, decimal amount) in planned)
        {
            months[month - 1] = amount;
        }

        return months;
    }
}
