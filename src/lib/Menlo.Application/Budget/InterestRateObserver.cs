using Menlo.Lib.Budget;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.Enums;
using Menlo.Lib.GlobalVariables.ValueObjects;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Application.Budget;

/// <summary>
/// Plans the home loan of the current year's budget and of next year's again, when an interest rate changes. A year before
/// that is over, so its budget stays as it is.
/// </summary>
/// <param name="context">Where the budgets are.</param>
/// <param name="time">The clock, which says what month it is.</param>
internal sealed class InterestRateObserver(IBudgetContext context, TimeProvider time) : IGlobalVariableObserver
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> BeforeSavingAsync(GlobalVariableChange change, CancellationToken cancellationToken)
    {
        if (change.Kind != GlobalVariableKind.InterestRate)
        {
            return [];
        }

        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        IReadOnlyList<Dated<InterestRate>> rates = change.AllAfter<InterestRate>();
        string? message = null;
        BudgetAggregate? yearBefore = null;
        foreach (int year in new[] { currentMonth.Year, currentMonth.Year + 1 })
        {
            BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
            if (budget?.FollowInterestRates(rates, currentMonth, yearBefore) is { } repayment)
            {
                message ??= PlanSentences.Repayment(repayment, currentMonth.Year);
            }

            yearBefore = budget;
        }

        return message is null ? [] : [message];
    }
}
