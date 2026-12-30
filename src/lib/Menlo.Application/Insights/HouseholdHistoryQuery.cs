using Menlo.Application.Auth;
using Menlo.Application.Budget;
using Menlo.Application.Statements;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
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
                Categories = budget.Categories.Select(category => new { category.Id, category.Name, category.ParentId }).ToList(),
                Lines = budget.Lines
                    .Where(line => line.PayslipId == null)
                    .Select(line => new
                    {
                        line.Id,
                        line.Name,
                        line.CategoryId,
                        line.Direction,
                        line.LineType,
                        line.CanBeCut,
                        line.CopiedFromLineId,
                        IsSeasonal = line.SeasonalVariations.Any(),
                        Planned = line.PlannedAmounts.Select(planned => new { planned.Month, planned.Amount }).ToList(),
                        Changes = line.Changes.ToList(),
                        YearlyChanges = line.YearlyChanges.ToList(),
                        ConditionalChanges = line.ConditionalChanges.ToList()
                    })
                    .ToList(),
                Income = budget.Lines.Where(line => line.PayslipId == null && line.Direction == LineDirection.Income).ToList(),
                Triggers = budget.Triggers
                    .Select(trigger => new { trigger.Id, trigger.Name, trigger.ExpectedMonth, trigger.State })
                    .ToList()
            })
            .AsSplitQuery()
            .ToListAsync(cancellationToken);

        ILookup<BudgetId, PaidSplit> splits = await ReadSplitsAsync(cancellationToken);

        return new HouseholdHistory(
            BudgetCalendar.CurrentMonth(timeProvider.GetUtcNow()),
            [
                .. years.Select(year =>
                {
                    Dictionary<TriggerId, int> triggerMonths = year.Triggers.ToDictionary(trigger => trigger.Id, trigger => trigger.ExpectedMonth);
                    Dictionary<TriggerId, int> happened = year.Triggers
                        .Where(trigger => trigger.State == TriggerState.Realized)
                        .ToDictionary(trigger => trigger.Id, trigger => trigger.ExpectedMonth);
                    Dictionary<LineId, Line> income = year.Income.ToDictionary(line => line.Id);
                    Dictionary<CategoryId, string> names = year.Categories.ToDictionary(category => category.Id, category => category.Name);

                    return new HistoryYear(
                        year.Year,
                        [
                            .. year.Categories.Select(category => new HistoryCategory(category.Id, category.Name)
                            {
                                FullName = category.ParentId is { } parent ? $"{names[parent]} / {category.Name}" : category.Name,
                                ParentId = category.ParentId
                            })
                        ],
                        [
                            .. year.Lines.Select(line =>
                            {
                                decimal[] planned = Months(line.Planned.Select(planned => (planned.Month, planned.Amount.Amount)));
                                return new HistoryLine(line.Id, line.Name, line.CategoryId, line.Direction, line.LineType, planned)
                                {
                                    CopiedFrom = line.CopiedFromLineId,
                                    IsSeasonal = line.IsSeasonal,
                                    CanBeCut = line.CanBeCut,
                                    PlannedByMember = income.TryGetValue(line.Id, out Line? paid) ? ByPayer(paid, planned, triggerMonths) : new Dictionary<UserId, IReadOnlyList<decimal>>(),
                                    Baseline = line.LineType == LineType.Event
                                        ? planned
                                        : [.. Enumerable.Range(1, PlanCalculator.MonthsInYear).Select(month =>
                                            PlanCalculator.BaselineFor(line.Changes, line.YearlyChanges, line.ConditionalChanges, happened, month).Amount)],
                                    TypedAmounts = [.. line.Changes.Select(change => new TypedAmount(change.Month, change.Amount.Amount))],
                                    KnownChanges =
                                    [
                                        .. line.YearlyChanges
                                            .Select(change => new KnownChange(change.FromMonth, change.Percent, change.Amount?.Amount))
                                            .Concat(line.ConditionalChanges.Join(
                                                year.Triggers.Where(trigger => trigger.State == TriggerState.Realized),
                                                change => change.TriggerId,
                                                trigger => trigger.Id,
                                                (change, trigger) => new KnownChange(trigger.ExpectedMonth, change.Percent, change.Amount?.Amount, trigger.Name)))
                                    ]
                                };
                            })
                        ],
                        MemberActuals.From(splits[year.Id].Select(split => split.Split)))
                    {
                        UnsortedCosts = [.. splits[year.Id].Select(split => split.Unsorted).OfType<UnsortedCost>()]
                    };
                })
            ],
            await ReadCoverageAsync(cancellationToken))
        {
            Members = await users.Users.AsNoTracking().ToDictionaryAsync(user => user.Id, user => user.DisplayName, cancellationToken)
        };
    }

    private async Task<ILookup<BudgetId, PaidSplit>> ReadSplitsAsync(CancellationToken cancellationToken)
    {
        var rows = await budgets.Payments
            .AsNoTracking()
            .SelectMany(payment => payment.Splits, (payment, split) => new
            {
                payment.BudgetId,
                payment.MemberId,
                payment.Kind,
                payment.Date,
                payment.Note,
                split.LineId,
                split.CategoryId,
                split.Amount
            })
            .ToListAsync(cancellationToken);

        return rows.ToLookup(
            row => row.BudgetId,
            row => new PaidSplit(
                new MemberSplit(row.MemberId, new ActualSplit(row.Kind, row.Date.Month, row.LineId, row.CategoryId, row.Amount.Amount)),
                row is { CategoryId: { } category, Note: { } note, Kind: not PaymentKind.IncomePayment }
                    ? new UnsortedCost(row.Date.Month, row.Date.Day, category, note, row.Kind == PaymentKind.Refund ? -row.Amount.Amount : row.Amount.Amount)
                    : null));
    }

    private static Dictionary<UserId, IReadOnlyList<decimal>> ByPayer(Line line, decimal[] planned, Dictionary<TriggerId, int> triggerMonths)
    {
        List<IReadOnlyList<Payer>> payers = [.. Enumerable.Range(1, PlanCalculator.MonthsInYear).Select(month => line.PayersFor(month, triggerMonths))];
        return payers.SelectMany(month => month).Select(payer => payer.UserId).Distinct().ToDictionary(
            member => member,
            member => (IReadOnlyList<decimal>)[.. planned.Zip(payers, (amount, month) => amount * month.Where(payer => payer.UserId == member).Sum(payer => payer.Percent) / 100m)]);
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

    // A split, and what it is when it is a cost without a line
    private sealed record PaidSplit(MemberSplit Split, UnsortedCost? Unsorted);
}
