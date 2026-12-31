using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Lib.Budget.Errors;

/// <summary>
/// Error indicating the budget already has a home loan.
/// </summary>
/// <param name="year">The budget's year.</param>
public sealed class HomeLoanExistsError(int year)
    : BudgetError("Budget.HomeLoanExists", $"The {year} budget already has a home loan.")
{
    /// <summary>
    /// Gets the budget's year.
    /// </summary>
    public int Year { get; } = year;
}

/// <summary>
/// Error indicating the budget has no home loan.
/// </summary>
/// <param name="year">The budget's year.</param>
public sealed class HomeLoanNotFoundError(int year)
    : BudgetError("Budget.HomeLoanNotFound", $"The {year} budget has no home loan.")
{
    /// <summary>
    /// Gets the budget's year.
    /// </summary>
    public int Year { get; } = year;
}

/// <summary>
/// Error indicating what is owed on the home loan isn't above zero or can't be stored.
/// </summary>
public sealed class InvalidHomeLoanOwedError()
    : BudgetError("Budget.InvalidHomeLoanOwed", "What you owe has to be more than R0, and no more than R9 999 999 999 999 999.99.");

/// <summary>
/// Error indicating the month at the end of which the home loan is owed isn't one the budget can plan from.
/// </summary>
/// <param name="reason">What is wrong with it.</param>
public sealed class InvalidHomeLoanMonthError(string reason)
    : BudgetError("Budget.InvalidHomeLoanMonth", reason);

/// <summary>
/// Error indicating the months left on the home loan aren't from 1 to <see cref="HomeLoan.MaxMonthsLeft"/>.
/// </summary>
/// <param name="monthsLeft">The months given.</param>
public sealed class InvalidHomeLoanMonthsLeftError(int monthsLeft)
    : BudgetError("Budget.InvalidHomeLoanMonthsLeft", $"The months left are from 1 to {HomeLoan.MaxMonthsLeft}.")
{
    /// <summary>
    /// Gets the months given.
    /// </summary>
    public int MonthsLeft { get; } = monthsLeft;
}

/// <summary>
/// Error indicating no interest rate counts on the first day the home loan is planned for.
/// </summary>
/// <param name="on">The day.</param>
public sealed class HomeLoanRateMissingError(DateOnly on)
    : BudgetError("Budget.HomeLoanRateMissing", $"There is no interest rate that counts on {on:yyyy-MM-dd}. Enter one in Settings first.")
{
    /// <summary>
    /// Gets the day no rate counts on.
    /// </summary>
    public DateOnly On { get; } = on;
}

/// <summary>
/// Error indicating a line the budget has can't be used for the home loan.
/// </summary>
/// <param name="kind">What the line was chosen for.</param>
/// <param name="lineId">The line.</param>
/// <param name="reason">Why it can't be used.</param>
public sealed class HomeLoanLineNotUsableError(HomeLoanLineKind kind, LineId lineId, string reason)
    : BudgetError("Budget.HomeLoanLineNotUsable", reason)
{
    /// <summary>
    /// Gets what the line was chosen for.
    /// </summary>
    public HomeLoanLineKind Kind { get; } = kind;

    /// <summary>
    /// Gets the line.
    /// </summary>
    public LineId LineId { get; } = lineId;
}

/// <summary>
/// Error indicating a change was asked of a line whose amounts the home loan works out.
/// </summary>
/// <param name="lineId">The line.</param>
public sealed class LineIsWorkedOutByHomeLoanError(LineId lineId)
    : BudgetError(
        "Budget.LineIsWorkedOutByHomeLoan",
        "The home loan works out this line's amount, so it takes no commits, yearly changes, seasonal variations, conditional changes or percentage, and it can't become an event line or part of a payslip. Override a single month instead, or remove the home loan first.")
{
    /// <summary>
    /// Gets the line.
    /// </summary>
    public LineId LineId { get; } = lineId;
}

/// <summary>
/// Error indicating the amount of a withdrawal from the home loan isn't above zero or can't be stored.
/// </summary>
public sealed class InvalidHomeLoanWithdrawalAmountError()
    : BudgetError("Budget.InvalidHomeLoanWithdrawalAmount", "A withdrawal has to be more than R0, and no more than R9 999 999 999 999 999.99.");

/// <summary>
/// Error indicating the home loan can't have a withdrawal on a date.
/// </summary>
/// <param name="reason">What is wrong with it.</param>
public sealed class InvalidHomeLoanWithdrawalDateError(string reason)
    : BudgetError("Budget.InvalidHomeLoanWithdrawalDate", reason);

/// <summary>
/// Error indicating the home loan has no such withdrawal.
/// </summary>
/// <param name="withdrawalId">The withdrawal.</param>
public sealed class HomeLoanWithdrawalNotFoundError(HomeLoanWithdrawalId withdrawalId)
    : BudgetError("Budget.HomeLoanWithdrawalNotFound", "That withdrawal has gone.")
{
    /// <summary>
    /// Gets the withdrawal.
    /// </summary>
    public HomeLoanWithdrawalId WithdrawalId { get; } = withdrawalId;
}
