using CSharpFunctionalExtensions;
using Menlo.AI.Analysis;
using Menlo.Application.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Budget;

/// <summary>
/// Pass 2 of the agent for a year: gathers the plan and what the rules found, and asks the model to analyse them.
/// </summary>
public sealed class YearAnalysisHandlers(
    IBudgetContext context,
    BudgetViewHandlers views,
    YearAnalyst analyst,
    TimeProvider time)
{
    /// <summary>
    /// Analyses a year with one model call over its plan and findings.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The analysis, or why there is none: the year has no budget, or the model pass failed, in which case the
    /// problems wait for the next run.</returns>
    public async Task<Result<YearAnalysis, BudgetError>> AnalyseAsync(int year, CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.Budgets.AsNoTracking().SingleOrDefaultAsync(b => b.Year == year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        Result<BudgetViewDto, BudgetError> household = await views.GetHouseholdAsync(year, cancellationToken);
        if (household.IsFailure)
        {
            return household.Error;
        }

        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        Actuals actuals = await context.ReadActualsAsync(budget.Id, cancellationToken);
        IReadOnlyList<Finding> findings = RulesPass.Run(year, currentMonth, budget.Lines, actuals);

        List<AnalysisNet> nets =
        [
            .. (household.Value.Members ?? []).Select(member => new AnalysisNet(member.Name, member.NetPlanned)),
            new AnalysisNet("Household", household.Value.Totals.NetPlanned)
        ];
        List<AnalysisLine> lines =
        [
            .. budget.Lines.OrderBy(line => line.Direction).ThenBy(line => line.Name).Select(line =>
            {
                decimal[] planned = new decimal[PlanCalculator.MonthsInYear];
                foreach (PlannedAmount amount in line.PlannedAmounts)
                {
                    planned[amount.Month - 1] = amount.Amount.Amount;
                }

                return new AnalysisLine(line.Id, line.Name, line.Direction, line.LineType, line.CanBeCut, planned);
            })
        ];

        Result<YearAnalysis, ModelPassError> analysis = await analyst.AnalyseAsync(
            new YearAnalysisInput(year, currentMonth.Month, lines, nets, findings), cancellationToken);

        return analysis.IsSuccess ? analysis.Value : analysis.Error;
    }
}
