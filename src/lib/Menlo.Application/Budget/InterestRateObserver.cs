using Menlo.Lib.Budget;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.Enums;
using Menlo.Lib.GlobalVariables.ValueObjects;
using System.Globalization;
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
                message ??= Sentence(repayment, currentMonth.Year);
            }

            yearBefore = budget;
        }

        return message is null ? [] : [message];
    }

    // Such as "Your home loan repayment is planned at R 9 816 from June. That is R 168 a month less.", or nothing when it is
    // the same in whole rand
    private static string? Sentence(HomeLoanRepaymentChange repayment, int currentYear)
    {
        decimal after = PlanSentences.InWholeRand(repayment.After.Amount);
        decimal difference = after - PlanSentences.InWholeRand(repayment.Before.Amount);
        if (difference == 0m)
        {
            return null;
        }

        string month = repayment.Month.ToString(repayment.Month.Year == currentYear ? "MMMM" : "MMMM yyyy", CultureInfo.InvariantCulture);

        return $"Your home loan repayment is planned at {PlanSentences.Rand(after)} from {month}. "
            + $"That is {PlanSentences.Rand(Math.Abs(difference))} a month {(difference < 0m ? "less" : "more")}.";
    }
}
