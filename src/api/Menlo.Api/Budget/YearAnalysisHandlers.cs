using CSharpFunctionalExtensions;
using Menlo.AI.Analysis;
using Menlo.Application.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.EntityFrameworkCore;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Budget;

/// <summary>
/// Pass 2 of the agent for a year: gathers the budget, what was paid, each line's earlier years and what the rules
/// found, and hands them to the analysis agent, which reads what it needs of them through its tools.
/// </summary>
public sealed class YearAnalysisHandlers(
    IBudgetContext context,
    BudgetViewHandlers views,
    AnalysisAgent agent,
    TimeProvider time)
{
    /// <summary>
    /// Analyses a year with the analysis agent.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The analysis, or why there is none: the year has no budget, or the model pass failed, in which case the
    /// problems wait for the next run.</returns>
    public async Task<Result<YearAnalysis, BudgetError>> AnalyseAsync(int year, CancellationToken cancellationToken)
    {
        Result<YearAnalysisInput, BudgetError> input = await ReadInputAsync(year, cancellationToken);
        if (input.IsFailure)
        {
            return input.Error;
        }

        Result<YearAnalysis, ModelPassError> analysis = await agent.AnalyseAsync(input.Value, cancellationToken);

        return analysis.IsSuccess ? analysis.Value : analysis.Error;
    }

    /// <summary>
    /// Gathers what the agents work on for a year: the budget, what was paid, the members, each line's earlier years and
    /// what the rules found.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The input, or why there is none: the year has no budget.</returns>
    public async Task<Result<YearAnalysisInput, BudgetError>> ReadInputAsync(int year, CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.Budgets.AsNoTracking().SingleOrDefaultAsync(b => b.Year == year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        Actuals actuals = await context.ReadActualsAsync(budget.Id, cancellationToken);
        MemberActuals memberActuals = await context.ReadMemberActualsAsync(budget.Id, cancellationToken);
        IReadOnlyDictionary<UserId, string> members = await views.ReadMemberNamesAsync(budget, memberActuals, cancellationToken);
        IReadOnlyList<Finding> findings = RulesPass.Run(year, currentMonth, budget.Lines, actuals);

        Dictionary<LineId, LineHistory> histories = [];
        foreach (Line line in budget.Lines)
        {
            if (await context.ReadLineHistoryAsync(line.Id, cancellationToken) is { } history)
            {
                histories[line.Id] = history;
            }
        }

        return new YearAnalysisInput(budget, currentMonth, actuals, memberActuals, members, histories, findings);
    }
}
